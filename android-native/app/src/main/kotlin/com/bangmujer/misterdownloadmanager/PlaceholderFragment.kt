package com.bangmujer.misterdownloadmanager

import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import androidx.fragment.app.Fragment
import com.bangmujer.misterdownloadmanager.databinding.FragmentPlaceholderBinding

/** Placeholder tab sampai slice port berikutnya. */
class PlaceholderFragment : Fragment() {

    private var _binding: FragmentPlaceholderBinding? = null
    private val binding get() = _binding!!

    override fun onCreateView(
        inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?
    ): View {
        _binding = FragmentPlaceholderBinding.inflate(inflater, container, false)
        binding.title.text = requireArguments().getString(ARG_TITLE)
        binding.desc.text = requireArguments().getString(ARG_DESC) +
            "\n\nDibangun di slice port berikutnya."
        return binding.root
    }

    override fun onDestroyView() {
        super.onDestroyView()
        _binding = null
    }

    companion object {
        private const val ARG_TITLE = "title"
        private const val ARG_DESC = "desc"
        fun newInstance(title: String, desc: String) = PlaceholderFragment().apply {
            arguments = Bundle().apply {
                putString(ARG_TITLE, title)
                putString(ARG_DESC, desc)
            }
        }
    }
}
