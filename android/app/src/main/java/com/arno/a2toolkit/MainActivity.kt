package com.arno.a2toolkit

import android.Manifest
import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.content.pm.PackageManager
import android.graphics.Color
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.net.Uri
import android.os.Build
import android.os.Bundle
import android.os.Handler
import android.os.Looper
import android.provider.Settings
import android.text.InputType
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.view.WindowInsets
import android.view.WindowInsetsController
import android.view.WindowManager
import android.webkit.WebResourceError
import android.webkit.WebResourceRequest
import android.webkit.WebView
import android.webkit.WebViewClient
import android.widget.Button
import android.widget.EditText
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.Switch
import android.widget.TextView
import android.window.OnBackInvokedDispatcher
import com.google.mlkit.vision.barcode.common.Barcode
import com.google.mlkit.vision.codescanner.GmsBarcodeScannerOptions
import com.google.mlkit.vision.codescanner.GmsBarcodeScanning
import org.json.JSONObject
import java.util.concurrent.Executors

/**
 * Opens the toolkit's phone page full screen. The first time, the QR code on the toolkit's Phone
 * Map page gives the address and key; after that the app finds the PC on the home network by
 * itself. Event alerts are copied from the toolkit each time it connects and ring on the phone
 * on their own schedule, at home or away.
 */
class MainActivity : Activity() {
    private val main = Handler(Looper.getMainLooper())
    private val worker = Executors.newSingleThreadExecutor()
    private lateinit var web: WebView
    private lateinit var home: ScrollView
    private lateinit var status: TextView
    private lateinit var alerts: TextView
    private lateinit var alertsSwitch: Switch
    private lateinit var exactButton: Button
    private var connected: Link? = null
    private var searching = false

    // While the page is open, copy the alert choice again now and then, in case it was changed on the PC.
    private val resync = object : Runnable {
        override fun run() {
            connected?.let { link -> worker.execute { Toolkit.state(link)?.let { state -> main.post { copyAlerts(state) } } } }
            main.postDelayed(this, 5 * 60_000L)
        }
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        EventAlarms.channel(this)
        window.decorView.setBackgroundColor(NAVY)
        // Draw into the camera cutout too, rather than leave a black strip over the page.
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) {
            window.setDecorFitsSystemWindows(false)
            window.attributes = window.attributes.apply { layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_ALWAYS }
        } else if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.P)
            window.attributes = window.attributes.apply { layoutInDisplayCutoutMode = WindowManager.LayoutParams.LAYOUT_IN_DISPLAY_CUTOUT_MODE_SHORT_EDGES }

        web = WebView(this).apply {
            setBackgroundColor(NAVY)
            settings.javaScriptEnabled = true
            settings.domStorageEnabled = true
            settings.mediaPlaybackRequiresUserGesture = false
            visibility = View.GONE
            webViewClient = object : WebViewClient() {
                override fun onReceivedError(view: WebView, request: WebResourceRequest, error: WebResourceError) {
                    if (!request.isForMainFrame) return
                    connected = null
                    showHome()
                    status.text = "Lost the toolkit. Looking for it again…"
                    connect()
                }
            }
        }
        home = ScrollView(this).apply { addView(homeScreen()) }
        val root = FrameLayout(this).apply {
            addView(home, ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT)
            addView(web, ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT)
        }
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R)
            root.setOnApplyWindowInsetsListener { _, insets ->
                val bars = insets.getInsets(WindowInsets.Type.systemBars() or WindowInsets.Type.displayCutout())
                home.setPadding(bars.left, bars.top, bars.right, bars.bottom)
                insets
            }
        setContentView(root)

        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.TIRAMISU) {
            onBackInvokedDispatcher.registerOnBackInvokedCallback(OnBackInvokedDispatcher.PRIORITY_DEFAULT) { back() }
            if (checkSelfPermission(Manifest.permission.POST_NOTIFICATIONS) != PackageManager.PERMISSION_GRANTED)
                requestPermissions(arrayOf(Manifest.permission.POST_NOTIFICATIONS), 1)
        }
    }

    @Deprecated("Android 13 and later use the back callback")
    override fun onBackPressed() = back()

    /** Back from the page goes to the app's home screen; back from there closes the app. */
    private fun back() {
        if (web.visibility == View.VISIBLE) showHome() else finish()
    }

    override fun onResume() {
        super.onResume()
        web.onResume()
        showAlerts()
        EventAlarms.schedule(this)
        if (web.visibility == View.VISIBLE) main.post(resync) else connect()
    }

    override fun onPause() {
        super.onPause()
        web.onPause()
        main.removeCallbacks(resync)
    }

    /** Opens the page with the saved key; without one, or when the PC has a new one, finds the PC
     *  on the network and asks it for the key, which takes a click on Allow there. */
    private fun connect() {
        if (searching) return
        searching = true
        status.text = "Looking for the toolkit…"
        val link = Toolkit.saved(this)
        worker.execute {
            val opened = link?.let { Toolkit.find(this, it) }
            if (opened != null) {
                main.post { done(); open(opened.first, opened.second) }
                return@execute
            }
            val found = Toolkit.search(this, link?.host, link?.port ?: 8766)
            if (found == null) {
                main.post { done("Couldn't find the toolkit on this network. Check it's running with Phone Map turned on, and that this phone is on the same Wi-Fi as the PC.") }
                return@execute
            }
            main.post { status.text = "Found ${found.computer}. Click Allow on the PC to connect this phone." }
            when (val answer = Toolkit.pair(this, found, deviceName())) {
                is Pairing.Allowed -> {
                    val state = Toolkit.state(answer.link)
                    main.post {
                        Toolkit.save(this, answer.link)
                        if (state == null) done("Allowed, but the toolkit stopped answering. Try again.") else { done(); open(answer.link, state) }
                    }
                }
                Pairing.Denied -> main.post { done("Not allowed on the PC.") }
                Pairing.Busy -> main.post { done("Another phone is waiting for an answer on the PC. Try again in a minute.") }
                Pairing.NoAnswer -> main.post { done("No answer from the PC. Try again, and click Allow when it asks.") }
            }
        }
    }

    private fun done(message: String? = null) {
        searching = false
        message?.let { status.text = it }
    }

    private fun open(link: Link, state: JSONObject) {
        Toolkit.save(this, link)
        copyAlerts(state)
        showPage(link)
    }

    /** The name the phone goes by in its settings, else its model. */
    private fun deviceName() =
        Settings.Global.getString(contentResolver, Settings.Global.DEVICE_NAME)?.takeIf { it.isNotBlank() } ?: Build.MODEL

    private fun copyAlerts(state: JSONObject) {
        val chosen = state.optJSONObject("toolkit")?.optJSONObject("alerts") ?: return
        EventAlarms.sync(this, Alerts.from(chosen))
        showAlerts()
    }

    private fun showPage(link: Link) {
        connected = link
        status.text = "Connected to ${link.host}."
        if (web.url != link.page) web.loadUrl(link.page)
        web.visibility = View.VISIBLE
        home.visibility = View.GONE
        window.addFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) window.insetsController?.let {
            it.hide(WindowInsets.Type.systemBars())
            it.systemBarsBehavior = WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE
        }
        main.removeCallbacks(resync)
        main.postDelayed(resync, 5 * 60_000L)
    }

    private fun showHome() {
        web.visibility = View.GONE
        home.visibility = View.VISIBLE
        window.clearFlags(WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON)
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.R) window.insetsController?.show(WindowInsets.Type.systemBars())
        main.removeCallbacks(resync)
        showAlerts()
    }

    private fun use(text: String?) {
        val link = text?.let { Link.parse(it) }
        if (link == null) {
            status.text = "That isn't the toolkit's phone link. It starts with http:// and ends with ?k= and a key."
            return
        }
        Toolkit.save(this, link)
        connect()
    }

    private fun scan() {
        val options = GmsBarcodeScannerOptions.Builder().setBarcodeFormats(Barcode.FORMAT_QR_CODE).build()
        GmsBarcodeScanning.getClient(this, options).startScan()
            .addOnSuccessListener { use(it.rawValue) }
            .addOnFailureListener { status.text = "The scanner didn't start (${it.message}). You can type the link instead." }
    }

    private fun typeLink() {
        val field = EditText(this).apply {
            hint = "http://192.168.1.10:8766/?k=…"
            inputType = InputType.TYPE_TEXT_VARIATION_URI
            setText(Toolkit.saved(this@MainActivity)?.page ?: "")
        }
        AlertDialog.Builder(this)
            .setTitle("The toolkit's phone link")
            .setMessage("It's under the QR code on the toolkit's Phone Map page.")
            .setView(field)
            .setPositiveButton("Connect") { _, _ -> use(field.text.toString()) }
            .setNegativeButton("Cancel", null)
            .show()
    }

    private fun showAlerts() {
        alerts.text = EventAlarms.describe(this)
        alertsSwitch.isChecked = EventAlarms.enabled(this)
        exactButton.visibility = if (EventAlarms.exact(this)) View.GONE else View.VISIBLE
    }

    private fun homeScreen(): View {
        val column = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(20), dp(24), dp(20), dp(24))
        }
        column.addView(ImageView(this).apply { setImageResource(R.drawable.logo) }, LinearLayout.LayoutParams(dp(120), dp(120)).apply { gravity = Gravity.CENTER_HORIZONTAL })
        column.addView(text("A2 Toolkit", 22f, TEXT, bold = true).apply { gravity = Gravity.CENTER })
        column.addView(text("The toolkit's phone page, full screen.", 14f, MUTED).apply { gravity = Gravity.CENTER; setPadding(0, dp(2), 0, dp(16)) })

        val connection = card(column, "Connection")
        status = text("", 14f, TEXT2)
        connection.addView(status)
        connection.addView(button("Find the toolkit", primary = true) { connect() })
        connection.addView(text("Searches your Wi-Fi for the PC. The first time, click Allow on the PC.", 12.5f, MUTED).apply { setPadding(0, dp(8), 0, 0) })
        connection.addView(button("Scan QR code instead") { scan() })
        connection.addView(button("Type the link") { typeLink() })

        val events = card(column, "Event alerts")
        alertsSwitch = Switch(this).apply {
            text = "Alerts on this phone"
            setTextColor(TEXT)
            textSize = 15f
            setOnCheckedChangeListener { _, on -> if (on != EventAlarms.enabled(context)) { EventAlarms.enable(context, on); showAlerts() } }
        }
        events.addView(alertsSwitch)
        alerts = text("", 13.5f, TEXT2).apply { setPadding(0, dp(8), 0, 0) }
        events.addView(alerts)
        events.addView(text("They follow the toolkit's Event Alerts page, are copied each time the app connects, and ring on their own schedule, even away from home.", 12.5f, MUTED).apply { setPadding(0, dp(8), 0, 0) })
        exactButton = button("Allow alerts on the minute") {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.S)
                startActivity(Intent(Settings.ACTION_REQUEST_SCHEDULE_EXACT_ALARM, Uri.parse("package:$packageName")))
        }
        events.addView(exactButton)

        column.addView(text("Controls the toolkit only, never the game.", 12f, MUTED).apply { gravity = Gravity.CENTER; setPadding(0, dp(12), 0, 0) })
        return column
    }

    private fun card(parent: LinearLayout, title: String): LinearLayout {
        val card = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(dp(16), dp(14), dp(16), dp(16))
            background = rounded(SURFACE, LINE, 12)
        }
        card.addView(text(title.uppercase(), 11.5f, MUTED, bold = true).apply { letterSpacing = 0.1f; setPadding(0, 0, 0, dp(10)) })
        parent.addView(card, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT).apply { bottomMargin = dp(12) })
        return card
    }

    private fun button(label: String, primary: Boolean = false, act: () -> Unit) = Button(this).apply {
        text = label
        isAllCaps = false
        textSize = 15f
        setTextColor(if (primary) NAVY else TEXT)
        typeface = Typeface.DEFAULT_BOLD
        background = if (primary) rounded(ACCENT, ACCENT, 10) else rounded(SURFACE2, LINE2, 10)
        stateListAnimator = null
        setOnClickListener { act() }
        layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(48)).apply { topMargin = dp(10) }
    }

    private fun text(value: String, size: Float, color: Int, bold: Boolean = false) = TextView(this).apply {
        text = value
        textSize = size
        setTextColor(color)
        if (bold) typeface = Typeface.DEFAULT_BOLD
    }

    private fun rounded(fill: Int, stroke: Int, radius: Int) = GradientDrawable().apply {
        setColor(fill)
        setStroke(dp(1), stroke)
        cornerRadius = dp(radius).toFloat()
    }

    private fun dp(value: Int) = (value * resources.displayMetrics.density).toInt()

    private companion object {
        val NAVY = Color.parseColor("#080D16")
        val SURFACE = Color.parseColor("#101A29")
        val SURFACE2 = Color.parseColor("#152236")
        val LINE = Color.parseColor("#26364C")
        val LINE2 = Color.parseColor("#3A5270")
        val TEXT = Color.parseColor("#E8EEF7")
        val TEXT2 = Color.parseColor("#A8B7CA")
        val MUTED = Color.parseColor("#71839A")
        val ACCENT = Color.parseColor("#339DFF")
    }
}
