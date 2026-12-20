package com.arno.a2toolkit

import android.content.Context
import android.net.ConnectivityManager
import android.net.Uri
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.Inet4Address
import java.net.URL
import java.util.concurrent.ExecutorCompletionService
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit

/** Where the toolkit's phone page is: the PC's address, its port and the key from the QR code. */
data class Link(val host: String, val port: Int, val key: String) {
    val page get() = "http://$host:$port/?k=${Uri.encode(key)}"

    companion object {
        /** The QR code holds the page's address, such as http://192.168.1.74:8766/?k=…. */
        fun parse(text: String): Link? {
            val uri = runCatching { Uri.parse(text.trim()) }.getOrNull() ?: return null
            val host = uri.host ?: return null
            val key = uri.getQueryParameter("k") ?: return null
            if (uri.scheme != "http" || key.isBlank()) return null
            return Link(host, if (uri.port > 0) uri.port else 8766, key)
        }
    }
}

/** A PC on the network running the toolkit with its phone page on. */
data class Found(val host: String, val port: Int, val computer: String)

/** How asking the PC for the key went. */
sealed interface Pairing {
    data class Allowed(val link: Link) : Pairing
    object Denied : Pairing
    object Busy : Pairing
    object NoAnswer : Pairing
}

/** Finds and talks to the toolkit on the home network. Calls block, so run them off the main thread. */
object Toolkit {
    private const val PREFS = "toolkit"

    fun saved(context: Context): Link? {
        val prefs = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
        val key = prefs.getString("key", null) ?: return null
        return Link(prefs.getString("host", "") ?: "", prefs.getInt("port", 8766), key)
    }

    fun save(context: Context, link: Link) {
        context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit()
            .putString("host", link.host).putInt("port", link.port).putString("key", link.key).apply()
    }

    /** This phone's id for the PC to remember it by; made once. */
    fun phoneId(context: Context): String {
        val prefs = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
        return prefs.getString("phone", null) ?: java.util.UUID.randomUUID().toString().also { prefs.edit().putString("phone", it).apply() }
    }

    private fun request(url: String, post: Boolean = false, connectMs: Int = 1500): Pair<Int, String>? = runCatching {
        val connection = URL(url).openConnection() as HttpURLConnection
        connection.connectTimeout = connectMs
        connection.readTimeout = 3000
        connection.useCaches = false
        if (post) {
            connection.requestMethod = "POST"
            connection.doOutput = true
            connection.outputStream.close()
        }
        try {
            val code = connection.responseCode
            code to ((if (code < 400) connection.inputStream else connection.errorStream)?.bufferedReader()?.readText() ?: "")
        } finally {
            connection.disconnect()
        }
    }.getOrNull()

    /** Whether the toolkit answers at this address; it says so without the key. */
    private fun hello(host: String, port: Int, connectMs: Int): Found? {
        val (code, body) = request("http://$host:$port/hello", connectMs = connectMs) ?: return null
        if (code != 200) return null
        val json = runCatching { JSONObject(body) }.getOrNull() ?: return null
        if (json.optString("app") != "arno-a2-toolkit") return null
        return Found(host, port, json.optString("computer", host))
    }

    /** Looks for the toolkit at the last address, then on every address on the phone's network. */
    fun search(context: Context, last: String?, port: Int = 8766): Found? {
        if (!last.isNullOrEmpty()) hello(last, port, 1500)?.let { return it }
        return scan(neighbours(context).filter { it != last }) { host -> hello(host, port, 700) }
    }

    /** Asks the PC for the key; it gives it after Allow is clicked there, or at once for a remembered phone. */
    fun pair(context: Context, found: Found, device: String): Pairing {
        val base = "http://${found.host}:${found.port}/pair"
        val (code, body) = request("$base?device=${Uri.encode(device)}&phone=${Uri.encode(phoneId(context))}", post = true) ?: return Pairing.NoAnswer
        if (code == 409) return Pairing.Busy
        if (code != 200) return Pairing.NoAnswer
        var reply = runCatching { JSONObject(body) }.getOrNull() ?: return Pairing.NoAnswer
        val id = reply.optString("id")
        // The PC waits a minute for a click; ask every second until it's in.
        val until = System.currentTimeMillis() + 75_000
        while (!reply.has("key")) {
            if (System.currentTimeMillis() > until) return Pairing.NoAnswer
            Thread.sleep(1000)
            val (status, text) = request("$base?id=${Uri.encode(id)}") ?: continue
            when (status) {
                200 -> reply = runCatching { JSONObject(text) }.getOrNull() ?: return Pairing.NoAnswer
                202 -> continue
                403 -> return Pairing.Denied
                else -> return Pairing.NoAnswer
            }
        }
        return Pairing.Allowed(Link(found.host, reply.optInt("port", found.port), reply.getString("key")))
    }

    /** The toolkit's state, or null when it doesn't answer there or the key is wrong. */
    fun state(link: Link, connectMs: Int = 1500): JSONObject? = runCatching {
        val connection = URL("http://${link.host}:${link.port}/state?k=${Uri.encode(link.key)}").openConnection() as HttpURLConnection
        connection.connectTimeout = connectMs
        connection.readTimeout = 3000
        connection.useCaches = false
        try {
            if (connection.responseCode != 200) null
            else JSONObject(connection.inputStream.bufferedReader().readText())
        } finally {
            connection.disconnect()
        }
    }.getOrNull()

    /** Tries the last address first, then every address on the phone's network, and keeps the one
     *  that answers with this key, so the app still connects when the PC's address changes. */
    fun find(context: Context, link: Link): Pair<Link, JSONObject>? {
        if (link.host.isNotEmpty()) state(link)?.let { return link to it }
        return scan(neighbours(context).filter { it != link.host }) { host -> link.copy(host = host).let { candidate -> state(candidate, 700)?.let { candidate to it } } }
    }

    /** Tries every host at once, a few dozen at a time, and returns the first that answers. */
    private fun <T : Any> scan(hosts: List<String>, attempt: (String) -> T?): T? {
        if (hosts.isEmpty()) return null
        val pool = Executors.newFixedThreadPool(48)
        try {
            val search = ExecutorCompletionService<T?>(pool)
            for (host in hosts)
                search.submit { attempt(host) }
            repeat(hosts.size) {
                val found = search.poll(8, TimeUnit.SECONDS)?.get() ?: return@repeat
                return found
            }
            return null
        } finally {
            pool.shutdownNow()
        }
    }

    /** The other addresses on the phone's Wi-Fi network: its /24, the size of almost every home network. */
    private fun neighbours(context: Context): List<String> {
        val manager = context.getSystemService(ConnectivityManager::class.java)
        val properties = manager.getLinkProperties(manager.activeNetwork) ?: return emptyList()
        val own = properties.linkAddresses.map { it.address }.filterIsInstance<Inet4Address>().firstOrNull { !it.isLoopbackAddress }
            ?: return emptyList()
        val bytes = own.address.map { it.toInt() and 0xff }
        val prefix = "${bytes[0]}.${bytes[1]}.${bytes[2]}."
        return (1..254).filter { it != bytes[3] }.map { prefix + it }
    }
}
