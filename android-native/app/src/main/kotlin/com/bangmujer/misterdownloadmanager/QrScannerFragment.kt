package com.bangmujer.misterdownloadmanager

import android.Manifest
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.content.pm.PackageManager
import android.graphics.BitmapFactory
import android.net.Uri
import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.Toast
import androidx.activity.result.contract.ActivityResultContracts
import androidx.camera.core.CameraSelector
import androidx.camera.core.ImageAnalysis
import androidx.camera.core.ImageProxy
import androidx.camera.core.Preview
import androidx.camera.lifecycle.ProcessCameraProvider
import androidx.core.content.ContextCompat
import androidx.fragment.app.Fragment
import com.bangmujer.misterdownloadmanager.databinding.FragmentQrBinding
import com.google.mlkit.vision.barcode.BarcodeScannerOptions
import com.google.mlkit.vision.barcode.BarcodeScanning
import com.google.mlkit.vision.barcode.common.Barcode
import com.google.mlkit.vision.common.InputImage
import java.util.concurrent.ExecutorService
import java.util.concurrent.Executors

/**
 * Pindai QR (slice 5): kamera (CameraX + ML Kit) + pilih gambar
 * (zxing decode) + ketik teks jadi QR. Port QrScannerScreen Dart.
 * Hasil pindaian bisa dibuka di browser atau disalin.
 */
class QrScannerFragment : Fragment() {
    private var _binding: FragmentQrBinding? = null
    private val binding get() = _binding!!
    private var cameraExecutor: ExecutorService? = null
    private var cameraRunning = false

    private val pickImage = registerForActivityResult(ActivityResultContracts.GetContent()) { uri: Uri? ->
        if (uri == null) return@registerForActivityResult
        try {
            val bytes = requireContext().contentResolver.openInputStream(uri)?.use { it.readBytes() }
                ?: return@registerForActivityResult
            val bitmap = BitmapFactory.decodeByteArray(bytes, 0, bytes.size)
                ?: run { showResult(null); return@registerForActivityResult }
            showResult(QrCode.decode(bitmap))
        } catch (e: Exception) {
            Toast.makeText(requireContext(), "Gagal membaca gambar: " + e.message, Toast.LENGTH_SHORT).show()
        }
    }

    private val requestCamera = registerForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        if (granted) startCamera() else Toast.makeText(requireContext(), "Izin kamera ditolak.", Toast.LENGTH_SHORT).show()
    }

    override fun onCreateView(
        inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?
    ): View {
        _binding = FragmentQrBinding.inflate(inflater, container, false)
        binding.makeQrButton.setOnClickListener {
            val text = binding.qrInput.text.toString().trim()
            if (text.isEmpty()) return@setOnClickListener
            try {
                val png = QrCode.pngBytes(text)
                binding.qrImage.setImageBitmap(BitmapFactory.decodeByteArray(png, 0, png.size))
                binding.qrImage.visibility = View.VISIBLE
                binding.resultText.text = "Kode QR untuk: $text"
                binding.resultRow.visibility = View.GONE
            } catch (e: Exception) {
                Toast.makeText(requireContext(), "Gagal membuat QR: " + e.message, Toast.LENGTH_SHORT).show()
            }
        }
        binding.pickImageButton.setOnClickListener { pickImage.launch("image/*") }
        binding.cameraButton.setOnClickListener {
            if (cameraRunning) {
                stopCamera()
            } else if (ContextCompat.checkSelfPermission(requireContext(), Manifest.permission.CAMERA)
                == PackageManager.PERMISSION_GRANTED) {
                startCamera()
            } else {
                requestCamera.launch(Manifest.permission.CAMERA)
            }
        }
        binding.openResultButton.setOnClickListener {
            val value = binding.resultText.tag as? String ?: return@setOnClickListener
            openInBrowser(value)
        }
        binding.copyResultButton.setOnClickListener {
            val value = binding.resultText.tag as? String ?: return@setOnClickListener
            val cm = requireContext().getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
            cm.setPrimaryClip(ClipData.newPlainText("qr", value))
            Toast.makeText(requireContext(), "Disalin.", Toast.LENGTH_SHORT).show()
        }
        return binding.root
    }

    private fun openInBrowser(value: String) {
        val activity = requireActivity() as MainActivity
        // Kembali ke tab Browser (pop overlay) lalu muat URL-nya.
        activity.supportFragmentManager.popBackStack()
        activity.navigateToBrowser()
        activity.browserFragment()?.loadUrl(value)
    }

    private fun showResult(value: String?) {
        if (value == null) {
            binding.resultText.text = "Tidak ada kode QR di gambar itu."
            binding.resultRow.visibility = View.GONE
            return
        }
        binding.resultText.text = "Hasil: $value"
        binding.resultText.tag = value
        binding.resultRow.visibility = View.VISIBLE
    }

    private fun startCamera() {
        cameraExecutor = Executors.newSingleThreadExecutor()
        binding.previewView.visibility = View.VISIBLE
        binding.cameraButton.text = "Berhenti kamera"
        cameraRunning = true
        val providerFuture = ProcessCameraProvider.getInstance(requireContext())
        providerFuture.addListener({
            val provider = providerFuture.get()
            val preview = Preview.Builder().build().also {
                it.setSurfaceProvider(binding.previewView.surfaceProvider)
            }
            val scanner = BarcodeScanning.getClient(
                BarcodeScannerOptions.Builder()
                    .setBarcodeFormats(Barcode.FORMAT_QR_CODE)
                    .build())
            val analysis = ImageAnalysis.Builder()
                .setBackpressureStrategy(ImageAnalysis.STRATEGY_KEEP_ONLY_LATEST)
                .build()
            analysis.setAnalyzer(cameraExecutor!!) { image: ImageProxy ->
                val mediaImage = image.image
                if (mediaImage != null) {
                    val input = InputImage.fromMediaImage(mediaImage, image.imageInfo.rotationDegrees)
                    scanner.process(input)
                        .addOnSuccessListener { barcodes ->
                            val value = barcodes.firstOrNull()?.rawValue
                            if (value != null) {
                                activity?.runOnUiThread {
                                    showResult(value)
                                    stopCamera()
                                }
                            }
                        }
                        .addOnCompleteListener { image.close() }
                } else {
                    image.close()
                }
            }
            try {
                provider.unbindAll()
                provider.bindToLifecycle(
                    viewLifecycleOwner, CameraSelector.DEFAULT_BACK_CAMERA, preview, analysis)
            } catch (e: Exception) {
                Toast.makeText(requireContext(), "Kamera gagal: " + e.message, Toast.LENGTH_SHORT).show()
                stopCamera()
            }
        }, ContextCompat.getMainExecutor(requireContext()))
    }

    private fun stopCamera() {
        cameraRunning = false
        binding.previewView.visibility = View.GONE
        binding.cameraButton.text = "📷 Pindai kamera"
        try {
            ProcessCameraProvider.getInstance(requireContext()).get().unbindAll()
        } catch (e: Exception) { }
        cameraExecutor?.shutdown()
        cameraExecutor = null
    }

    override fun onDestroyView() {
        stopCamera()
        super.onDestroyView()
        _binding = null
    }
}
