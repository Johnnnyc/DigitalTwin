import ctypes
from ctypes import wintypes
from serial.win32 import setupapi, kernel32

DIGCF_PRESENT = 0x00000002
DIGCF_DEVICEINTERFACE = 0x00000010
SPDRP_DEVICEDESC = 0x00000000
SPDRP_HARDWAREID = 0x00000001
SPDRP_FRIENDLYNAME = 0x0000000C
INVALID_HANDLE_VALUE = wintypes.HANDLE(-1).value
ERROR_NO_MORE_ITEMS = 259
ERROR_INSUFFICIENT_BUFFER = 122

class GUID(ctypes.Structure):
    _fields_ = [
        ('Data1', wintypes.DWORD),
        ('Data2', wintypes.WORD),
        ('Data3', wintypes.WORD),
        ('Data4', wintypes.BYTE * 8),
    ]

class SP_DEVINFO_DATA(ctypes.Structure):
    _fields_ = [
        ('cbSize', wintypes.DWORD),
        ('ClassGuid', GUID),
        ('DevInst', wintypes.DWORD),
        ('Reserved', wintypes.PULONG),
    ]

class SP_DEVICE_INTERFACE_DATA(ctypes.Structure):
    _fields_ = [
        ('cbSize', wintypes.DWORD),
        ('InterfaceClassGuid', GUID),
        ('Flags', wintypes.DWORD),
        ('Reserved', wintypes.PULONG),
    ]

class SP_DEVICE_INTERFACE_DETAIL_DATA_W(ctypes.Structure):
    _fields_ = [
        ('cbSize', wintypes.DWORD),
        ('DevicePath', ctypes.c_wchar * 1),
    ]

GUID_DEVINTERFACE_COMPORT = GUID(
    0x86E0D1E0, 0x8089, 0x11D0,
    (0x9C, 0xE4, 0x08, 0x00, 0x3E, 0x30, 0x1F, 0x73)
)

GUID_DEVINTERFACE_SERENUM_BUS_ENUMERATOR = GUID(
    0x4D36E978, 0xE325, 0x11CE,
    (0xBF, 0xC1, 0x08, 0x00, 0x2B, 0xE1, 0x03, 0x18)
)

def _get_string(hdev_info, dev_info, prop_id):
    buf = ctypes.create_unicode_buffer(512)
    result = setupapi.SetupDiGetDeviceRegistryPropertyW(
        hdev_info, ctypes.byref(dev_info), prop_id, None,
        ctypes.cast(buf, ctypes.POINTER(wintypes.BYTE)),
        ctypes.sizeof(buf), None
    )
    if result:
        return buf.value
    return None

def comports():
    ports = []
    hdev_info = setupapi.SetupDiGetClassDevsW(
        ctypes.byref(GUID_DEVINTERFACE_COMPORT), None, None,
        DIGCF_PRESENT | DIGCF_DEVICEINTERFACE
    )
    if hdev_info == INVALID_HANDLE_VALUE:
        return ports

    dev_info = SP_DEVINFO_DATA()
    dev_info.cbSize = ctypes.sizeof(SP_DEVINFO_DATA)
    idx = 0

    while setupapi.SetupDiEnumDeviceInfo(hdev_info, idx, ctypes.byref(dev_info)):
        idx += 1
        dev_iface = SP_DEVICE_INTERFACE_DATA()
        dev_iface.cbSize = ctypes.sizeof(SP_DEVICE_INTERFACE_DATA)
        if not setupapi.SetupDiEnumDeviceInterfaces(
            hdev_info, None, ctypes.byref(GUID_DEVINTERFACE_COMPORT), idx - 1, ctypes.byref(dev_iface)
        ):
            continue

        required_size = wintypes.DWORD()
        setupapi.SetupDiGetDeviceInterfaceDetailW(
            hdev_info, ctypes.byref(dev_iface), None, 0, ctypes.byref(required_size), None
        )

        detail_data = (ctypes.c_char * required_size.value)()
        detail = ctypes.cast(detail_data, ctypes.POINTER(SP_DEVICE_INTERFACE_DETAIL_DATA_W))
        detail.contents.cbSize = ctypes.sizeof(SP_DEVICE_INTERFACE_DETAIL_DATA_W)

        if not setupapi.SetupDiGetDeviceInterfaceDetailW(
            hdev_info, ctypes.byref(dev_iface), detail, required_size, None, None
        ):
            continue

        port_name = detail.contents.DevicePath
        description = _get_string(hdev_info, dev_info, SPDRP_FRIENDLYNAME) or \
                      _get_string(hdev_info, dev_info, SPDRP_DEVICEDESC) or port_name

        hwid = _get_string(hdev_info, dev_info, SPDRP_HARDWAREID) or ""

        class ListPortInfo:
            def __init__(self, device, description, hwid):
                self.device = device
                self.description = description
                self.hwid = hwid

        ports.append(ListPortInfo(port_name, description, hwid))

    setupapi.SetupDiDestroyDeviceInfoList(hdev_info)
    return ports