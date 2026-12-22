"""Offline tests for DWG conversion failure paths."""
import os
import sys
import unittest
from pathlib import Path
from unittest.mock import Mock, patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "tools"))
import dwg_converter as dwg


class ConverterTests(unittest.TestCase):
    @patch.object(dwg.time, "sleep")
    def test_retry_only_busy(self, sleep):
        busy = Exception("busy")
        busy.hresult = -2147418111
        call = Mock(side_effect=[busy, "opened"])
        self.assertEqual(dwg._acad_retry(call), "opened")
        sleep.assert_called_once()
        failed = Mock(side_effect=PermissionError("locked"))
        with self.assertRaises(PermissionError):
            dwg._acad_retry(failed)
        failed.assert_called_once()

    @patch.dict(os.environ, SW_POLISH_DWG_CONVERTER="autocad")
    @patch.object(dwg, "convert_dxf_to_dwg_autocad", side_effect=PermissionError("locked"))
    @patch.object(dwg, "find_tool", return_value="converter")
    @patch.object(dwg, "convert")
    def test_fallback_uses_only_patched_input(self, convert, find, acad):
        result = dwg.convert_dxf_to_dwg("locked.dxf", "out.dwg", lambda: "patched.dxf")
        self.assertEqual(result, "libredwg")
        convert.assert_called_once_with("patched.dxf", "out.dwg", "converter")

    @patch.dict(os.environ, SW_POLISH_DWG_CONVERTER="libredwg")
    @patch.object(dwg, "convert")
    def test_failed_patch_stops_conversion(self, convert):
        with self.assertRaises(PermissionError):
            dwg.convert_dxf_to_dwg("raw.dxf", "out.dwg", Mock(side_effect=PermissionError()))
        convert.assert_not_called()


if __name__ == "__main__":
    unittest.main()
