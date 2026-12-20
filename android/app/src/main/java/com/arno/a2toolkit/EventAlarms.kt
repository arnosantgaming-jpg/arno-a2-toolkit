package com.arno.a2toolkit

import android.app.AlarmManager
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.os.Build
import org.json.JSONObject
import java.text.DateFormat
import java.util.Date

/** The event alerts chosen in the toolkit, copied each time the app connects. */
data class Alerts(val shugo: Boolean, val invasion: Boolean, val rift: Boolean, val riftHour: Int, val minutes: Int, val merchant: Boolean = false) {
    val events get() = shugo || invasion || rift
    val any get() = events || merchant

    companion object {
        fun from(json: JSONObject) = Alerts(
            json.optBoolean("shugo"), json.optBoolean("invasion"), json.optBoolean("rift"),
            json.optInt("riftHour", 2), json.optInt("minutes", 2), json.optBoolean("merchant"))
    }
}

/** An alert to ring at [at]: the events starting at [start], and whether the merchant's stock changes then. */
data class Due(val at: Long, val start: Long, val events: List<String>, val merchant: Boolean)

/**
 * The game's timed events, on the same schedule as the toolkit: the Shugo Festival on the hour,
 * a Dimensional Invasion at half past, and the Spacetime Rift every three hours at the chosen
 * rift hour, all in UTC; and the Black Cloud Merchant's new stock on the hour. Only the clock is
 * needed, so alerts work away from the PC.
 */
object EventAlarms {
    const val SHUGO = "Shugo Festival"
    const val INVASION = "Dimensional Invasion"
    const val RIFT = "Spacetime Rift"
    private const val CHANNEL = "events"
    private const val PREFS = "alerts"
    const val MERCHANT = "Black Cloud Merchant has new stock"
    private const val MINUTE = 60_000L
    private const val HOUR = 60 * MINUTE

    /** The chosen events that start at this minute. */
    fun startingAt(start: Long, on: Alerts): List<String> {
        val minute = (start / MINUTE) % 60
        val hour = (start / (60 * MINUTE)) % 24
        return buildList {
            if (minute == 0L && on.shugo) add(SHUGO)
            if (minute == 30L && on.invasion) add(INVASION)
            if (minute == 0L && on.rift && hour % 3 == on.riftHour.toLong()) add(RIFT)
        }
    }

    /** The next start whose alert time comes after [now], and the events at it. */
    fun next(now: Long, on: Alerts): Pair<Long, List<String>>? {
        if (!on.events) return null
        var start = (now / MINUTE + 1) * MINUTE
        repeat(3 * 60 + on.minutes + 1) {
            val names = startingAt(start, on)
            if (names.isNotEmpty() && start - on.minutes * MINUTE > now) return start to names
            start += MINUTE
        }
        return null
    }

    /** The next alert after [now]: an event's, minutes before it, or the merchant's on the hour; one when they meet. */
    fun due(now: Long, on: Alerts): Due? {
        val event = next(now, on)?.let { Due(it.first - on.minutes * MINUTE, it.first, it.second, false) }
        val stock = if (on.merchant) ((now / HOUR + 1) * HOUR).let { Due(it, it, emptyList(), true) } else null
        return when {
            event == null -> stock
            stock == null -> event
            event.at == stock.at -> event.copy(merchant = true)
            else -> if (event.at < stock.at) event else stock
        }
    }

    fun saved(context: Context): Alerts? {
        val prefs = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE)
        if (!prefs.contains("minutes")) return null
        return Alerts(prefs.getBoolean("shugo", false), prefs.getBoolean("invasion", false), prefs.getBoolean("rift", false),
            prefs.getInt("riftHour", 2), prefs.getInt("minutes", 2), prefs.getBoolean("merchant", false))
    }

    /** Alerts on this phone can be switched off without changing them in the toolkit. */
    fun enabled(context: Context) = context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).getBoolean("enabled", true)

    fun enable(context: Context, on: Boolean) {
        context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit().putBoolean("enabled", on).apply()
        schedule(context)
    }

    /** Copies the toolkit's choice and sets the next alarm from it. */
    fun sync(context: Context, alerts: Alerts) {
        context.getSharedPreferences(PREFS, Context.MODE_PRIVATE).edit()
            .putBoolean("shugo", alerts.shugo).putBoolean("invasion", alerts.invasion).putBoolean("rift", alerts.rift)
            .putInt("riftHour", alerts.riftHour).putInt("minutes", alerts.minutes).putBoolean("merchant", alerts.merchant).apply()
        schedule(context)
    }

    /** Sets one alarm, for the next alert; each alarm sets the one after it. */
    fun schedule(context: Context, now: Long = System.currentTimeMillis()) {
        val alarms = context.getSystemService(AlarmManager::class.java)
        val intent = PendingIntent.getBroadcast(context, 0, Intent(context, AlarmReceiver::class.java),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE)
        val on = saved(context)
        val upcoming = if (on != null && enabled(context)) due(now, on) else null
        if (upcoming == null) {
            alarms.cancel(intent)
            return
        }
        val at = upcoming.at
        if (exact(context)) alarms.setExactAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, at, intent)
        else alarms.setAndAllowWhileIdle(AlarmManager.RTC_WAKEUP, at, intent)
    }

    /** Without exact alarms Android may hold an alert back by several minutes while the phone sleeps. */
    fun exact(context: Context) =
        Build.VERSION.SDK_INT < Build.VERSION_CODES.S || context.getSystemService(AlarmManager::class.java).canScheduleExactAlarms()

    /** What the app last copied, for its home screen. */
    fun describe(context: Context): String {
        val on = saved(context) ?: return "Not copied from the toolkit yet. Connect once to copy your event alerts."
        if (!on.any) return "No event alerts are chosen in the toolkit."
        val names = listOfNotNull(SHUGO.takeIf { on.shugo }, INVASION.takeIf { on.invasion }, RIFT.takeIf { on.rift })
        val upcoming = due(System.currentTimeMillis(), on)
        val time = DateFormat.getTimeInstance(DateFormat.SHORT)
        val chosen = listOfNotNull(
            names.takeIf { it.isNotEmpty() }?.let { it.joinToString(", ") + ", ${on.minutes} min before." },
            "Black Cloud Merchant's new stock, every hour.".takeIf { on.merchant })
        return chosen.joinToString("\n") +
            (upcoming?.let { "\nNext: ${title(it, on.minutes)} at ${time.format(Date(it.at))}" } ?: "")
    }

    fun channel(context: Context) {
        val channel = NotificationChannel(CHANNEL, "Event alerts", NotificationManager.IMPORTANCE_HIGH)
        channel.description = "Shugo Festival, Dimensional Invasion, Spacetime Rift and the Black Cloud Merchant's new stock"
        channel.enableVibration(true)
        context.getSystemService(NotificationManager::class.java).createNotificationChannel(channel)
    }

    private fun title(due: Due, minutes: Int) =
        if (due.events.isEmpty()) MERCHANT else due.events.joinToString(" and ") + if (minutes > 0) " in $minutes min" else " now"

    fun notify(context: Context, due: Due, minutes: Int) {
        channel(context)
        val open = PendingIntent.getActivity(context, 0, Intent(context, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)
        val time = DateFormat.getTimeInstance(DateFormat.SHORT).format(Date(due.start))
        val text = when {
            due.events.isEmpty() -> "Open the merchant to see whether it has skins."
            due.merchant -> "Starts at $time. $MERCHANT."
            else -> "Starts at $time"
        }
        val notification = Notification.Builder(context, CHANNEL)
            .setSmallIcon(android.R.drawable.ic_popup_reminder)
            .setContentTitle(title(due, minutes))
            .setContentText(text)
            .setContentIntent(open)
            .setAutoCancel(true)
            .setCategory(Notification.CATEGORY_REMINDER)
            .build()
        runCatching { context.getSystemService(NotificationManager::class.java).notify((due.start / 1000).toInt(), notification) }
    }
}

class AlarmReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val on = EventAlarms.saved(context)
        if (on != null && EventAlarms.enabled(context)) {
            // The alarm rang for the alert just due; one held back more than a minute is dropped.
            val now = System.currentTimeMillis()
            val due = EventAlarms.due(now - 61_000L, on)
            if (due != null && due.at <= now + 1_000L)
                EventAlarms.notify(context, due, on.minutes)
        }
        EventAlarms.schedule(context, System.currentTimeMillis() + 1000)
    }
}

/** Alarms are forgotten when the phone restarts, so set the next one again. */
class BootReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) = EventAlarms.schedule(context)
}
