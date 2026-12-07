"""Side-screen presence checks. Does not open USB."""
from __future__ import annotations

import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))


def test_panel_present_without_usb_stack():
    from panel_detect import panel_present
    ids = ["USB\\VID_1234&PID_5678\\1", "USB\\VID_87AD&PID_70DB\\9"]
    assert panel_present(enumerate_ids=lambda: ids, env={}) is True
    assert panel_present(enumerate_ids=lambda: ["USB\\VID_0000&PID_0000\\1"], env={}) is False
    assert panel_present(enumerate_ids=lambda: (_ for _ in ()).throw(OSError("probe")), env={}) is False
    assert panel_present(enumerate_ids=lambda: [], env={"TOKENTRACKER_TRCC_FORCE": "1"}) is True
    assert panel_present(enumerate_ids=lambda: ids, env={"TOKENTRACKER_TRCC_DISABLE": "1"}) is False


def test_open_skips_libusb_when_panel_absent():
    import device
    import panel_detect
    original_present = panel_detect.panel_present
    original_backend = device.get_backend
    device.get_backend = lambda: (_ for _ in ()).throw(AssertionError("libusb should stay unloaded"))
    panel_detect.panel_present = lambda *args, **kwargs: False
    try:
        try:
            device.BulkLcd().open()
        except RuntimeError as exc:
            assert "未检测到副屏" in str(exc)
        else:
            raise AssertionError("expected missing panel")
    finally:
        panel_detect.panel_present = original_present
        device.get_backend = original_backend


if __name__ == "__main__":
    test_panel_present_without_usb_stack()
    test_open_skips_libusb_when_panel_absent()
    print("ok")
