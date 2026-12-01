package com.example.batteryhealth.shizuku

import android.content.ComponentName
import android.content.ServiceConnection
import android.content.pm.PackageManager
import android.os.IBinder
import com.example.batteryhealth.BuildConfig
import com.example.batteryhealth.IShellService
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.withContext
import kotlinx.coroutines.withTimeout
import kotlinx.coroutines.withTimeoutOrNull
import rikka.shizuku.Shizuku
import kotlin.coroutines.resume

enum class ShizukuState { NOT_RUNNING, UNSUPPORTED, NO_PERMISSION, READY }

object ShizukuShell {

    private const val PERMISSION_REQUEST_CODE = 1001

    private val userServiceArgs = Shizuku.UserServiceArgs(
        ComponentName(BuildConfig.APPLICATION_ID, ShellService::class.java.name)
    )
        .daemon(false)
        .processNameSuffix("shell")
        .debuggable(BuildConfig.DEBUG)
        .version(BuildConfig.VERSION_CODE)

    private val mutex = Mutex()

    @Volatile
    private var service: IShellService? = null
    private var pending: CompletableDeferred<IShellService>? = null

    private val connection = object : ServiceConnection {
        override fun onServiceConnected(name: ComponentName?, binder: IBinder?) {
            if (binder != null && binder.pingBinder()) {
                val s = IShellService.Stub.asInterface(binder)
                service = s
                pending?.complete(s)
            } else {
                pending?.completeExceptionally(IllegalStateException("Shizuku サービスに接続できません"))
            }
        }

        override fun onServiceDisconnected(name: ComponentName?) {
            service = null
        }
    }

    fun state(): ShizukuState {
        if (!Shizuku.pingBinder()) return ShizukuState.NOT_RUNNING
        if (Shizuku.isPreV11()) return ShizukuState.UNSUPPORTED
        return if (Shizuku.checkSelfPermission() == PackageManager.PERMISSION_GRANTED) {
            ShizukuState.READY
        } else {
            ShizukuState.NO_PERMISSION
        }
    }

    /** アプリがバックグラウンドから起動された直後など、Binder 受信を待つ */
    suspend fun awaitBinder(timeoutMs: Long = 10_000): Boolean {
        if (Shizuku.pingBinder()) return true
        return withTimeoutOrNull(timeoutMs) {
            suspendCancellableCoroutine { cont ->
                val listener = object : Shizuku.OnBinderReceivedListener {
                    override fun onBinderReceived() {
                        Shizuku.removeBinderReceivedListener(this)
                        if (cont.isActive) cont.resume(true)
                    }
                }
                Shizuku.addBinderReceivedListenerSticky(listener)
                cont.invokeOnCancellation { Shizuku.removeBinderReceivedListener(listener) }
            }
        } ?: false
    }

    /** Shizuku の権限ダイアログを表示し、許可されたら true */
    suspend fun requestPermission(): Boolean = withContext(Dispatchers.Main) {
        if (state() == ShizukuState.READY) return@withContext true
        suspendCancellableCoroutine { cont ->
            val listener = object : Shizuku.OnRequestPermissionResultListener {
                override fun onRequestPermissionResult(requestCode: Int, grantResult: Int) {
                    if (requestCode != PERMISSION_REQUEST_CODE) return
                    Shizuku.removeRequestPermissionResultListener(this)
                    if (cont.isActive) cont.resume(grantResult == PackageManager.PERMISSION_GRANTED)
                }
            }
            Shizuku.addRequestPermissionResultListener(listener)
            cont.invokeOnCancellation { Shizuku.removeRequestPermissionResultListener(listener) }
            Shizuku.requestPermission(PERMISSION_REQUEST_CODE)
        }
    }

    private suspend fun obtainService(): IShellService {
        service?.let { if (it.asBinder().pingBinder()) return it }
        val deferred = mutex.withLock {
            pending?.takeIf { !it.isCompleted } ?: CompletableDeferred<IShellService>().also {
                pending = it
                withContext(Dispatchers.Main) {
                    Shizuku.bindUserService(userServiceArgs, connection)
                }
            }
        }
        return withTimeout(15_000) { deferred.await() }
    }

    /** shell 権限でコマンドを実行 */
    suspend fun exec(command: String): String = withContext(Dispatchers.IO) {
        check(state() == ShizukuState.READY) { "Shizuku が利用できません (${state()})" }
        obtainService().exec(command)
    }
}
