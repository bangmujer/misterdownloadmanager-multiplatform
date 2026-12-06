package com.bangmujer.misterdownloadmanager

import android.graphics.Bitmap
import android.graphics.Color
import com.google.zxing.BarcodeFormat
import com.google.zxing.BinaryBitmap
import com.google.zxing.DecodeHintType
import com.google.zxing.EncodeHintType
import com.google.zxing.LuminanceSource
import com.google.zxing.MultiFormatReader
import com.google.zxing.RGBLuminanceSource
import com.google.zxing.common.HybridBinarizer
import com.google.zxing.qrcode.QRCodeWriter
import java.io.ByteArrayOutputStream

/**
 * Kode QR (slice 5): encode via zxing-core (QRCodeWriter) + decode
 * dari Bitmap via ML Kit / zxing (lihat QrScannerFragment untuk kamera).
 * Port qrPngBytes / decodeQrFromImageBytes Dart (EC level L, modul 8px,
 * quiet zone 4 modul).
 */
object QrCode {
    fun pngBytes(content: String): ByteArray {
        val hints = mapOf(EncodeHintType.MARGIN to 4)
        val matrix = QRCodeWriter().encode(content, BarcodeFormat.QR_CODE, 0, 0, hints)
        val size = matrix.width
        val scale = 8
        val out = Bitmap.createBitmap(size * scale, size * scale, Bitmap.Config.ARGB_8888)
        for (y in 0 until size) {
            for (x in 0 until size) {
                val color = if (matrix.get(x, y)) Color.BLACK else Color.WHITE
                for (dy in 0 until scale) for (dx in 0 until scale) {
                    out.setPixel(x * scale + dx, y * scale + dy, color)
                }
            }
        }
        val stream = ByteArrayOutputStream()
        out.compress(Bitmap.CompressFormat.PNG, 100, stream)
        return stream.toByteArray()
    }

    /** Decode dari Bitmap (dipakai kamera ML Kit + pilih gambar). */
    fun decode(bitmap: Bitmap): String? {
        return try {
            val w = bitmap.width
            val h = bitmap.height
            val pixels = IntArray(w * h)
            bitmap.getPixels(pixels, 0, w, 0, 0, w, h)
            val source: LuminanceSource = RGBLuminanceSource(w, h, pixels)
            val reader = MultiFormatReader()
            reader.setHints(mapOf(
                DecodeHintType.TRY_HARDER to true,
                DecodeHintType.POSSIBLE_FORMATS to listOf(BarcodeFormat.QR_CODE)
            ))
            reader.decodeWithState(BinaryBitmap(HybridBinarizer(source))).text
        } catch (e: Exception) {
            null
        }
    }
}
