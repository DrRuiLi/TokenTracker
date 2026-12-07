"""Detect a plugged-in Thermalright side screen without opening it.

Uses SetupAPI (present USB devices only). This does not load libusb: enumerating
the bus through libusb crashes some PCs that have no 87AD:70DB panel.
"""
from __future__ import annotations

import ctypes
import logging
import os
from ctypes import wintypes
from typing import Callable, Iterable, List, Optional

log = logging.getLogger("trcc_dash.panel")

VID = 0x87AD
PID = 0x70DB

_DIGCF_PRESENT = 0x00000002
_DIGCF_ALLCLASSES = 0x00000004
_detect_failed = False


class _GUID(ctypes.Structure):
    _fields_ = [
        ("Data1", wintypes.DWORD),
        ("Data2", wintypes.WORD),
        ("Data3", wintypes.WORD),
        ("Data4", wintypes.BYTE * 8),
    ]


class _SP_DEVINFO_DATA(ctypes.Structure):
    _fields_ = [
        ("cbSize", wintypes.DWORD),
        ("ClassGuid", _GUID),
        ("DevInst", wintypes.DWORD),
        ("Reserved", ctypes.c_size_t),
    ]


def _invalid_handle(handle) -> bool:
    if not handle:
        return True
    invalid = ctypes.c_void_p(-1).value
    return handle == invalid or handle == (1 << 64) - 1


def _present_usb_instance_ids() -> List[str]:
    """Instance ids of USB devices that are plugged in right now."""
    if os.name != "nt":
        return []
    setup = ctypes.WinDLL("setupapi", use_last_error=True)
    setup.SetupDiGetClassDevsW.argtypes = [
        ctypes.c_void_p, wintypes.LPCWSTR, wintypes.HWND, wintypes.DWORD,
    ]
    setup.SetupDiGetClassDevsW.restype = ctypes.c_void_p
    setup.SetupDiEnumDeviceInfo.argtypes = [
        ctypes.c_void_p, wintypes.DWORD, ctypes.POINTER(_SP_DEVINFO_DATA),
    ]
    setup.SetupDiEnumDeviceInfo.restype = wintypes.BOOL
    setup.SetupDiGetDeviceInstanceIdW.argtypes = [
        ctypes.c_void_p,
        ctypes.POINTER(_SP_DEVINFO_DATA),
        wintypes.LPWSTR,
        wintypes.DWORD,
        ctypes.POINTER(wintypes.DWORD),
    ]
    setup.SetupDiGetDeviceInstanceIdW.restype = wintypes.BOOL
    setup.SetupDiDestroyDeviceInfoList.argtypes = [ctypes.c_void_p]
    setup.SetupDiDestroyDeviceInfoList.restype = wintypes.BOOL

    handle = setup.SetupDiGetClassDevsW(None, "USB", None, _DIGCF_PRESENT | _DIGCF_ALLCLASSES)
    if _invalid_handle(handle):
        raise OSError("SetupDiGetClassDevsW failed")
    found: List[str] = []
    try:
        index = 0
        while index < 4096:
            info = _SP_DEVINFO_DATA()
            info.cbSize = ctypes.sizeof(_SP_DEVINFO_DATA)
            if not setup.SetupDiEnumDeviceInfo(handle, index, ctypes.byref(info)):
                break
            index += 1
            buf = ctypes.create_unicode_buffer(512)
            if setup.SetupDiGetDeviceInstanceIdW(handle, ctypes.byref(info), buf, 512, None):
                found.append(buf.value)
    finally:
        setup.SetupDiDestroyDeviceInfoList(handle)
    return found


def panel_present(
    vid: int = VID,
    pid: int = PID,
    *,
    enumerate_ids: Optional[Callable[[], Iterable[str]]] = None,
    env: Optional[dict] = None,
) -> bool:
    """True when a side-screen USB device is currently plugged in.

    Fail closed: a probe error is treated as "not present" so the USB stack
    stays unloaded. ``TOKENTRACKER_TRCC_FORCE=1`` skips the probe.
    """
    global _detect_failed
    current = os.environ if env is None else env
    if str(current.get("TOKENTRACKER_TRCC_FORCE") or "") == "1":
        return True
    if str(current.get("TOKENTRACKER_TRCC_DISABLE") or "") == "1":
        return False
    try:
        vid_i = int(vid)
        pid_i = int(pid)
    except (TypeError, ValueError):
        return False
    needle = f"VID_{vid_i:04X}&PID_{pid_i:04X}"
    try:
        ids = (enumerate_ids or _present_usb_instance_ids)()
    except Exception as exc:
        if not _detect_failed:
            _detect_failed = True
            log.info("副屏检测失败，按未连接处理: %s", exc)
        return False
    return any(needle in str(item).upper() for item in ids)
