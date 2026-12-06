package com.runeterravault.app

import android.annotation.SuppressLint
import android.content.Intent
import android.graphics.Color
import android.net.Uri
import android.os.Bundle
import android.util.Base64
import android.webkit.JavascriptInterface
import android.webkit.WebChromeClient
import android.webkit.WebResourceRequest
import android.webkit.WebResourceResponse
import android.webkit.WebSettings
import android.webkit.WebView
import android.webkit.WebViewClient
import androidx.activity.OnBackPressedCallback
import androidx.appcompat.app.AppCompatActivity
import androidx.browser.customtabs.CustomTabsIntent
import androidx.webkit.WebViewAssetLoader
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder
import java.security.MessageDigest
import java.security.SecureRandom
import kotlin.concurrent.thread

class MainActivity : AppCompatActivity() {

    private lateinit var webView: WebView
    private lateinit var assetLoader: WebViewAssetLoader

    companion object {
        private const val LOCAL_ORIGIN = "https://app.runeterravault.local"
        private const val API_ORIGIN = "https://runeterravault.lmliheng.work"
        private const val HOLOS_ORIGIN = "https://holos.lmliheng.work"
        private const val CLIENT_ID = "hls_app_85adf41613cc5860"
        private const val REDIRECT_URI = "runeterravault://oauth/callback"
        private const val PREFS = "rv_oauth_prefs"
    }

    @SuppressLint("SetJavaScriptEnabled")
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)

        window.statusBarColor = Color.parseColor("#010A13")
        window.navigationBarColor = Color.parseColor("#010A13")

        assetLoader = WebViewAssetLoader.Builder()
            .setDomain("app.runeterravault.local")
            .addPathHandler("/", WebViewAssetLoader.AssetsPathHandler(this))
            .build()

        webView = WebView(this)
        setContentView(webView)

        val settings = webView.settings
        settings.javaScriptEnabled = true
        settings.domStorageEnabled = true
        settings.mediaPlaybackRequiresUserGesture = false
        settings.mixedContentMode = WebSettings.MIXED_CONTENT_ALWAYS_ALLOW
        settings.allowContentAccess = true
        settings.allowFileAccess = false

        webView.setBackgroundColor(Color.parseColor("#010A13"))
        webView.addJavascriptInterface(AndroidBridge(), "RuneterraVaultAndroid")
        webView.webChromeClient = WebChromeClient()

        webView.webViewClient = object : WebViewClient() {
            override fun shouldInterceptRequest(
                view: WebView?,
                request: WebResourceRequest?
            ): WebResourceResponse? {
                val uri = request?.url ?: return null
                if (uri.host == "app.runeterravault.local") {
                    val path = uri.path ?: "/"
                    if (path == "/" || path == "/oauth/callback") {
                        return assetLoader.shouldInterceptRequest(Uri.parse("$LOCAL_ORIGIN/index.html"))
                    }
                    val res = assetLoader.shouldInterceptRequest(uri)
                    if (res != null) return res
                    if (!path.contains('.')) {
                        return assetLoader.shouldInterceptRequest(Uri.parse("$LOCAL_ORIGIN/index.html"))
                    }
                }
                return super.shouldInterceptRequest(view, request)
            }

            override fun shouldOverrideUrlLoading(
                view: WebView?,
                request: WebResourceRequest?
            ): Boolean {
                val uri = request?.url ?: return false
                val host = uri.host ?: ""
                if (host == "app.runeterravault.local") {
                    return false
                }
                openExternal(uri.toString())
                return true
            }
        }

        onBackPressedDispatcher.addCallback(this, object : OnBackPressedCallback(true) {
            override fun handleOnBackPressed() {
                if (webView.canGoBack()) {
                    webView.goBack()
                } else {
                    finish()
                }
            }
        })

        webView.loadUrl("$LOCAL_ORIGIN/index.html")
        handleOAuthIntent(intent)
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        setIntent(intent)
        handleOAuthIntent(intent)
    }

    private fun openExternal(url: String) {
        try {
            startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(url)))
        } catch (_: Exception) {
        }
    }

    private fun handleOAuthIntent(intent: Intent?) {
        val data = intent?.data ?: return
        if (data.scheme != "runeterravault" || data.host != "oauth") return

        val code = data.getQueryParameter("code") ?: return
        val state = data.getQueryParameter("state") ?: ""
        val prefs = getSharedPreferences(PREFS, MODE_PRIVATE)
        val expectedState = prefs.getString("state", "") ?: ""
        val verifier = prefs.getString("verifier", "") ?: ""
        prefs.edit().clear().apply()

        if (expectedState.isNotEmpty() && state != expectedState) return
        if (verifier.isEmpty()) return

        thread {
            try {
                val form = "grant_type=authorization_code" +
                    "&client_id=${enc(CLIENT_ID)}" +
                    "&code=${enc(code)}" +
                    "&redirect_uri=${enc(REDIRECT_URI)}" +
                    "&code_verifier=${enc(verifier)}"

                val conn = (URL("$HOLOS_ORIGIN/oauth/token").openConnection() as HttpURLConnection).apply {
                    requestMethod = "POST"
                    doOutput = true
                    connectTimeout = 10_000
                    readTimeout = 10_000
                    setRequestProperty("Content-Type", "application/x-www-form-urlencoded")
                }
                conn.outputStream.use { it.write(form.toByteArray(Charsets.UTF_8)) }
                val tokText = conn.inputStream.bufferedReader().readText()
                val tokJson = JSONObject(tokText)
                val accessToken = tokJson.optString("access_token", "")
                if (accessToken.isEmpty()) return@thread

                val meConn = (URL("$API_ORIGIN/api/v1/auth/me").openConnection() as HttpURLConnection).apply {
                    requestMethod = "GET"
                    connectTimeout = 10_000
                    readTimeout = 10_000
                    setRequestProperty("Authorization", "Bearer $accessToken")
                }
                val meText = meConn.inputStream.bufferedReader().readText()
                val meJson = JSONObject(meText)

                val detail = JSONObject().apply {
                    put("accessToken", accessToken)
                    put("sub", meJson.optString("sub", ""))
                    put("username", meJson.optString("username", "Holos"))
                    put("isAdmin", meJson.optBoolean("isAdmin", false))
                    put("role", meJson.optString("role", "user"))
                }

                runOnUiThread {
                    val js = "window.dispatchEvent(new CustomEvent('rv-holos-token', { detail: $detail }));"
                    webView.evaluateJavascript(js, null)
                }
            } catch (_: Exception) {
            }
        }
    }

    private fun enc(v: String): String = URLEncoder.encode(v, "UTF-8")

    inner class AndroidBridge {
        @JavascriptInterface
        fun isNativeAndroid(): Boolean = true

        @JavascriptInterface
        fun openExternalUrl(url: String) {
            runOnUiThread { openExternal(url) }
        }

        @JavascriptInterface
        fun startHolosLogin() {
            val rnd = SecureRandom()
            val stateBytes = ByteArray(16).also { rnd.nextBytes(it) }
            val verifierBytes = ByteArray(32).also { rnd.nextBytes(it) }
            val flags = Base64.URL_SAFE or Base64.NO_PADDING or Base64.NO_WRAP
            val state = Base64.encodeToString(stateBytes, flags)
            val verifier = Base64.encodeToString(verifierBytes, flags)
            val digest = MessageDigest.getInstance("SHA-256").digest(verifier.toByteArray(Charsets.US_ASCII))
            val challenge = Base64.encodeToString(digest, flags)

            getSharedPreferences(PREFS, MODE_PRIVATE).edit()
                .putString("state", state)
                .putString("verifier", verifier)
                .apply()

            val authUri = Uri.parse(
                "$HOLOS_ORIGIN/oauth/authorize" +
                    "?client_id=${enc(CLIENT_ID)}" +
                    "&redirect_uri=${enc(REDIRECT_URI)}" +
                    "&response_type=code" +
                    "&scope=${enc("openid profile")}" +
                    "&state=${enc(state)}" +
                    "&code_challenge=${enc(challenge)}" +
                    "&code_challenge_method=S256"
            )

            runOnUiThread {
                try {
                    CustomTabsIntent.Builder().build().launchUrl(this@MainActivity, authUri)
                } catch (_: Exception) {
                    openExternal(authUri.toString())
                }
            }
        }
    }
}
