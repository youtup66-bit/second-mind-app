package app.aqli

import android.app.Activity
import android.content.Intent
import android.net.Uri
import android.os.Build
import android.provider.Settings
import android.webkit.WebView
import androidx.core.content.FileProvider
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import org.json.JSONObject
import java.io.File
import java.net.HttpURLConnection
import java.net.URI
import java.net.URL
import java.security.MessageDigest

class ApkUpdater(
    private val activity: Activity,
    private val web: WebView,
) {
    private val scope = CoroutineScope(Dispatchers.IO + SupervisorJob())
    private var pendingInstall: File? = null
    private var permissionScreenOpened = false

    fun check(serverOrigin: String) {
        scope.launch {
            try {
                emit(JSONObject().put("type", "checking"))
                val origin = normalizeOrigin(serverOrigin)
                val channel = when (activity.packageName) {
                    "app.aqli" -> "main"
                    "app.aqli.dev" -> "dev"
                    else -> throw IllegalStateException("معرّف حزمة APK غير معروف لتحديثات المؤسسة")
                }
                val manifest = JSONObject(fetchText("$origin/api/app-updates/$channel/latest"))
                val expectedHash = manifest.optString("sha256")
                val expectedSize = manifest.optLong("size")
                val downloadPath = manifest.optString("downloadUrl")
                val expectedPath = Regex("^/api/app-updates/$channel/[0-9]+-[a-f0-9]{16}\\.apk$")
                if (!expectedHash.matches(Regex("^[a-fA-F0-9]{64}$")) ||
                    expectedSize !in 4..(200L * 1024 * 1024) ||
                    !expectedPath.matches(downloadPath)
                ) {
                    throw IllegalStateException("بيانات تحديث APK التي أعادها الخادم غير صالحة")
                }

                emit(
                    JSONObject()
                        .put("type", "downloading")
                        .put("releaseName", manifest.optString("releaseName"))
                        .put("size", expectedSize)
                )
                val shared = File(activity.cacheDir, "shared")
                if (!shared.exists() && !shared.mkdirs()) {
                    throw IllegalStateException("تعذّر تجهيز مجلد تنزيل APK")
                }
                val apkFile = File(shared, "app-update.apk")
                downloadVerified("$origin$downloadPath", apkFile, expectedHash, expectedSize)
                val archive = activity.packageManager.getPackageArchiveInfo(
                    apkFile.absolutePath,
                    android.content.pm.PackageManager.GET_SIGNING_CERTIFICATES,
                ) ?: throw IllegalStateException("الملف المنزّل ليس APK صالحاً")
                if (archive.packageName != activity.packageName) {
                    throw IllegalStateException("هذا APK مخصص لتطبيق آخر")
                }

                val installed = activity.packageManager.getPackageInfo(
                    activity.packageName,
                    android.content.pm.PackageManager.GET_SIGNING_CERTIFICATES,
                )
                if (archive.longVersionCode <= installed.longVersionCode) {
                    apkFile.delete()
                    emit(
                        JSONObject()
                            .put("type", "uptodate")
                            .put("versionName", installed.versionName ?: "")
                            .put("versionCode", installed.longVersionCode)
                    )
                    return@launch
                }
                if (signerDigests(archive) != signerDigests(installed)) {
                    throw IllegalStateException("توقيع APK لا يطابق التطبيق المثبّت؛ أُوقف التثبيت لحماية التطبيق")
                }

                emit(
                    JSONObject()
                        .put("type", "verified")
                        .put("releaseName", manifest.optString("releaseName"))
                        .put("versionName", archive.versionName ?: "")
                        .put("versionCode", archive.longVersionCode)
                        .put("notes", manifest.optString("notes"))
                )
                requestInstall(apkFile)
            } catch (error: Exception) {
                emit(JSONObject().put("type", "error").put("message", error.message ?: "تعذّر جلب تحديث APK"))
            }
        }
    }

    fun resumePendingInstall() {
        if (!permissionScreenOpened) return
        permissionScreenOpened = false
        val apkFile = pendingInstall ?: return
        if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O &&
            !activity.packageManager.canRequestPackageInstalls()
        ) {
            pendingInstall = null
            emit(
                JSONObject()
                    .put("type", "error")
                    .put("message", "لم يُسمح للتطبيق بطلب تثبيت ملفات APK. فعّل الإذن ثم اضغط فحص التحديث مجدداً.")
            )
            return
        }
        pendingInstall = null
        launchInstaller(apkFile)
    }

    private fun requestInstall(apkFile: File) {
        activity.runOnUiThread {
            if (Build.VERSION.SDK_INT >= Build.VERSION_CODES.O &&
                !activity.packageManager.canRequestPackageInstalls()
            ) {
                pendingInstall = apkFile
                permissionScreenOpened = true
                emit(
                    JSONObject()
                        .put("type", "permission")
                        .put("message", "اسمح لهذا التطبيق بتثبيت التطبيقات من هذا المصدر، ثم وافق على التحديث الذي يعرضه Android.")
                )
                activity.startActivity(
                    Intent(
                        Settings.ACTION_MANAGE_UNKNOWN_APP_SOURCES,
                        Uri.parse("package:${activity.packageName}"),
                    )
                )
                return@runOnUiThread
            }
            launchInstaller(apkFile)
        }
    }

    private fun launchInstaller(apkFile: File) {
        try {
            val uri = FileProvider.getUriForFile(
                activity,
                "${activity.packageName}.files",
                apkFile,
            )
            val intent = Intent(Intent.ACTION_VIEW)
                .setDataAndType(uri, "application/vnd.android.package-archive")
                .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
            activity.startActivity(intent)
            emit(JSONObject().put("type", "installing"))
        } catch (error: Exception) {
            emit(JSONObject().put("type", "error").put("message", error.message ?: "تعذّر فتح مثبت Android"))
        }
    }

    private fun normalizeOrigin(value: String): String {
        val uri = try {
            URI(value.trim()).normalize()
        } catch (_: Exception) {
            throw IllegalArgumentException("أدخل عنوان HTTPS صالحاً للخادم")
        }
        if (uri.scheme != "https" || uri.host.isNullOrBlank() ||
            uri.rawUserInfo != null || uri.rawQuery != null || uri.rawFragment != null ||
            (uri.rawPath.isNotEmpty() && uri.rawPath != "/")
        ) {
            throw IllegalArgumentException("عنوان خادم التحديث يجب أن يكون HTTPS دون مسار أو بيانات دخول")
        }
        val port = if (uri.port == -1) "" else ":${uri.port}"
        return "https://${uri.host}$port"
    }

    private fun fetchText(url: String): String {
        val connection = openConnection(url)
        try {
            if (connection.responseCode !in 200..299) {
                throw IllegalStateException(
                    if (connection.responseCode == 404) "لا يوجد APK مرفوع لهذه القناة على الخادم"
                    else "تعذّر فحص تحديث APK (HTTP ${connection.responseCode})"
                )
            }
            return connection.inputStream.bufferedReader().use { it.readText() }
        } finally {
            connection.disconnect()
        }
    }

    private fun downloadVerified(url: String, target: File, expectedHash: String, expectedSize: Long) {
        val temporary = File(target.parentFile, "${target.name}.part")
        val connection = openConnection(url)
        try {
            if (connection.responseCode !in 200..299) {
                throw IllegalStateException("تعذّر تنزيل APK (HTTP ${connection.responseCode})")
            }
            val digest = MessageDigest.getInstance("SHA-256")
            var size = 0L
            connection.inputStream.use { input ->
                temporary.outputStream().use { output ->
                    val buffer = ByteArray(64 * 1024)
                    while (true) {
                        val count = input.read(buffer)
                        if (count < 0) break
                        size += count
                        if (size > expectedSize || size > 200L * 1024 * 1024) {
                            throw IllegalStateException("حجم APK يتجاوز الحجم المعلن من الخادم")
                        }
                        digest.update(buffer, 0, count)
                        output.write(buffer, 0, count)
                    }
                }
            }
            val actualHash = digest.digest().joinToString("") { "%02x".format(it) }
            if (size != expectedSize || !actualHash.equals(expectedHash, ignoreCase = true)) {
                throw IllegalStateException("تعذّر التحقق من سلامة APK المنزّل")
            }
            if (target.exists() && !target.delete()) throw IllegalStateException("تعذّر استبدال ملف APK المؤقت")
            if (!temporary.renameTo(target)) throw IllegalStateException("تعذّر حفظ APK بعد التحقق")
        } catch (error: Exception) {
            temporary.delete()
            throw error
        } finally {
            connection.disconnect()
        }
    }

    private fun openConnection(url: String): HttpURLConnection {
        val connection = URL(url).openConnection() as HttpURLConnection
        connection.connectTimeout = 15_000
        connection.readTimeout = 90_000
        connection.instanceFollowRedirects = false
        return connection
    }

    private fun signerDigests(info: android.content.pm.PackageInfo): Set<String> {
        val signers = info.signingInfo?.apkContentsSigners
            ?: throw IllegalStateException("تعذّر التحقق من توقيع APK")
        if (signers.isEmpty()) throw IllegalStateException("APK بلا توقيع صالح")
        return signers.map { signer ->
            MessageDigest.getInstance("SHA-256")
                .digest(signer.toByteArray())
                .joinToString("") { "%02x".format(it) }
        }.toSet()
    }

    private fun emit(event: JSONObject) {
        activity.runOnUiThread {
            web.evaluateJavascript("window.__aqliApkUpdate && window.__aqliApkUpdate($event)", null)
        }
    }
}
