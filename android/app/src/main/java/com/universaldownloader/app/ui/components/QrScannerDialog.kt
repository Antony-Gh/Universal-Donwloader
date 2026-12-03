package com.universaldownloader.app.ui.components

import android.Manifest
import android.content.pm.PackageManager
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.camera.core.CameraSelector
import androidx.camera.core.ImageAnalysis
import androidx.camera.core.ImageProxy
import androidx.camera.core.Preview
import androidx.camera.lifecycle.ProcessCameraProvider
import androidx.camera.view.PreviewView
import androidx.compose.foundation.BorderStroke
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.material3.AlertDialog
import androidx.compose.material3.Button
import androidx.compose.material3.ButtonDefaults
import androidx.compose.material3.Text
import androidx.compose.material3.TextButton
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.compose.ui.viewinterop.AndroidView
import androidx.core.content.ContextCompat
import androidx.lifecycle.compose.LocalLifecycleOwner
import com.google.zxing.BinaryBitmap
import com.google.zxing.DecodeHintType
import com.google.zxing.PlanarYUVLuminanceSource
import com.google.zxing.common.HybridBinarizer
import com.google.zxing.qrcode.QRCodeReader
import com.universaldownloader.app.ui.theme.AccentIndigo
import com.universaldownloader.app.ui.theme.AccentSky
import com.universaldownloader.app.ui.theme.SurfaceCard
import com.universaldownloader.app.ui.theme.TextPrimary
import com.universaldownloader.app.ui.theme.TextSecondary
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicBoolean

@Composable
fun QrScannerDialog(
    title: String,
    subtitle: String,
    cancelLabel: String,
    grantPermissionLabel: String,
    onQrCodeScanned: (String) -> Unit,
    onDismiss: () -> Unit,
) {
    val context = LocalContext.current
    val lifecycleOwner = LocalLifecycleOwner.current

    var hasCameraPermission by remember {
        mutableStateOf(
            ContextCompat.checkSelfPermission(context, Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED
        )
    }
    var errorMessage by remember { mutableStateOf<String?>(null) }

    val permissionLauncher = rememberLauncherForActivityResult(
        contract = ActivityResultContracts.RequestPermission(),
    ) { granted ->
        hasCameraPermission = granted
    }

    LaunchedEffect(Unit) {
        if (!hasCameraPermission) {
            permissionLauncher.launch(Manifest.permission.CAMERA)
        }
    }

    val alreadyHandled = remember { AtomicBoolean(false) }
    val analysisExecutor = remember { Executors.newSingleThreadExecutor() }
    val qrReader = remember { QRCodeReader() }

    DisposableEffect(Unit) {
        onDispose {
            runCatching { analysisExecutor.shutdown() }
        }
    }

    AlertDialog(
        onDismissRequest = onDismiss,
        containerColor = SurfaceCard,
        shape = RoundedCornerShape(16.dp),
        title = {
            Text(title, color = TextPrimary, fontWeight = FontWeight.Bold, fontSize = 17.sp)
        },
        text = {
            Column(
                verticalArrangement = Arrangement.spacedBy(10.dp),
                horizontalAlignment = Alignment.CenterHorizontally,
                modifier = Modifier.fillMaxWidth(),
            ) {
                Text(subtitle, color = TextSecondary, fontSize = 12.sp, textAlign = TextAlign.Center)

                if (hasCameraPermission) {
                    Box(
                        modifier = Modifier
                            .fillMaxWidth()
                            .height(270.dp)
                            .clip(RoundedCornerShape(12.dp))
                            .background(Color.Black),
                        contentAlignment = Alignment.Center,
                    ) {
                        AndroidView(
                            modifier = Modifier.fillMaxSize(),
                            factory = { ctx ->
                                val previewView = PreviewView(ctx).apply {
                                    implementationMode = PreviewView.ImplementationMode.COMPATIBLE
                                }
                                val providerFuture = ProcessCameraProvider.getInstance(ctx)
                                providerFuture.addListener(
                                    {
                                        try {
                                            val cameraProvider = providerFuture.get()
                                            val preview = Preview.Builder().build().also {
                                                it.surfaceProvider = previewView.surfaceProvider
                                            }
                                            val analysis = ImageAnalysis.Builder()
                                                .setBackpressureStrategy(ImageAnalysis.STRATEGY_KEEP_ONLY_LATEST)
                                                .build()
                                                .also { analyzer ->
                                                    analyzer.setAnalyzer(analysisExecutor) { imageProxy ->
                                                        try {
                                                            if (!alreadyHandled.get()) {
                                                                val decoded = decodeQrFromYuv(imageProxy, qrReader)
                                                                if (decoded != null &&
                                                                    (decoded.startsWith("http://", ignoreCase = true) ||
                                                                        decoded.startsWith("https://", ignoreCase = true)) &&
                                                                    alreadyHandled.compareAndSet(false, true)
                                                                ) {
                                                                    ContextCompat.getMainExecutor(ctx).execute {
                                                                        onQrCodeScanned(decoded)
                                                                    }
                                                                }
                                                            }
                                                        } finally {
                                                            imageProxy.close()
                                                        }
                                                    }
                                                }

                                            cameraProvider.unbindAll()
                                            cameraProvider.bindToLifecycle(
                                                lifecycleOwner,
                                                CameraSelector.DEFAULT_BACK_CAMERA,
                                                preview,
                                                analysis,
                                            )
                                        } catch (exc: Exception) {
                                            errorMessage = exc.message ?: "Camera initialization failed."
                                        }
                                    },
                                    ContextCompat.getMainExecutor(ctx),
                                )
                                previewView
                            },
                        )

                        // Centered viewfinder frame guide
                        Box(
                            modifier = Modifier
                                .size(180.dp)
                                .border(BorderStroke(2.dp, AccentSky), RoundedCornerShape(14.dp)),
                        )
                    }

                    errorMessage?.let { err ->
                        Text(err, color = Color(0xFFF87171), fontSize = 11.sp, textAlign = TextAlign.Center)
                    }
                } else {
                    Button(
                        onClick = { permissionLauncher.launch(Manifest.permission.CAMERA) },
                        colors = ButtonDefaults.buttonColors(containerColor = AccentIndigo),
                    ) {
                        Text(grantPermissionLabel, color = Color.White, fontWeight = FontWeight.Bold)
                    }
                }
            }
        },
        confirmButton = {
            TextButton(onClick = onDismiss) {
                Text(cancelLabel, color = TextSecondary)
            }
        },
    )
}

private fun decodeQrFromYuv(imageProxy: ImageProxy, reader: QRCodeReader): String? {
    val planes = imageProxy.planes
    if (planes.isEmpty()) return null
    val yPlane = planes[0]
    val yBuffer = yPlane.buffer
    val rowStride = yPlane.rowStride
    val width = imageProxy.width
    val height = imageProxy.height
    if (width <= 0 || height <= 0) return null

    val yBytes = ByteArray(yBuffer.remaining())
    yBuffer.get(yBytes)

    // Normalize tightly packed luminance buffer when rowStride > width
    val packedY = if (rowStride == width) {
        yBytes
    } else {
        ByteArray(width * height).also { out ->
            for (row in 0 until height) {
                val srcOffset = row * rowStride
                val copyLen = minOf(width, yBytes.size - srcOffset)
                if (copyLen > 0) System.arraycopy(yBytes, srcOffset, out, row * width, copyLen)
            }
        }
    }

    val hints = mapOf(DecodeHintType.TRY_HARDER to true)
    fun tryDecode(data: ByteArray, w: Int, h: Int): String? {
        return runCatching {
            val source = PlanarYUVLuminanceSource(data, w, h, 0, 0, w, h, false)
            reader.decode(BinaryBitmap(HybridBinarizer(source)), hints).text?.trim()
        }.getOrNull().also { reader.reset() }
    }

    return tryDecode(packedY, width, height) ?: run {
        // Rotate 90 degrees clockwise for portrait camera sensors
        val rot = ByteArray(width * height)
        for (y in 0 until height) {
            for (x in 0 until width) {
                rot[x * height + (height - y - 1)] = packedY[y * width + x]
            }
        }
        tryDecode(rot, height, width)
    }
}
