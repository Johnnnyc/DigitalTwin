import ctypes
from ctypes import wintypes

kernel32 = ctypes.WinDLL('kernel32', use_last_error=True)
setupapi = ctypes.WinDLL('setupapi', use_last_error=True)

GENERIC_READ = 0x80000000
GENERIC_WRITE = 0x40000000
OPEN_EXISTING = 3
FILE_FLAG_OVERLAPPED = 0x40000000
INVALID_HANDLE_VALUE = wintypes.HANDLE(-1).value

DTR_CONTROL_DISABLE = 0
DTR_CONTROL_ENABLE = 1
RTS_CONTROL_DISABLE = 0
RTS_CONTROL_ENABLE = 1

PURGE_RXCLEAR = 0x0008
PURGE_TXCLEAR = 0x0004

class DCB(ctypes.Structure):
    _fields_ = [
        ('DCBlength', wintypes.DWORD),
        ('BaudRate', wintypes.DWORD),
        ('fBinary', wintypes.DWORD, 1),
        ('fParity', wintypes.DWORD, 1),
        ('fOutxCtsFlow', wintypes.DWORD, 1),
        ('fOutxDsrFlow', wintypes.DWORD, 1),
        ('fDtrControl', wintypes.DWORD, 2),
        ('fDsrSensitivity', wintypes.DWORD, 1),
        ('fTXContinueOnXoff', wintypes.DWORD, 1),
        ('fOutX', wintypes.DWORD, 1),
        ('fInX', wintypes.DWORD, 1),
        ('fErrorChar', wintypes.DWORD, 1),
        ('fNull', wintypes.DWORD, 1),
        ('fRtsControl', wintypes.DWORD, 2),
        ('fAbortOnError', wintypes.DWORD, 1),
        ('fDummy2', wintypes.DWORD, 17),
        ('wReserved', wintypes.WORD),
        ('XonLim', wintypes.WORD),
        ('XoffLim', wintypes.WORD),
        ('ByteSize', wintypes.BYTE),
        ('Parity', wintypes.BYTE),
        ('StopBits', wintypes.BYTE),
        ('XonChar', ctypes.c_char),
        ('XoffChar', ctypes.c_char),
        ('ErrorChar', ctypes.c_char),
        ('EofChar', ctypes.c_char),
        ('EvtChar', ctypes.c_char),
        ('wReserved1', wintypes.WORD),
    ]

class COMMTIMEOUTS(ctypes.Structure):
    _fields_ = [
        ('ReadIntervalTimeout', wintypes.DWORD),
        ('ReadTotalTimeoutMultiplier', wintypes.DWORD),
        ('ReadTotalTimeoutConstant', wintypes.DWORD),
        ('WriteTotalTimeoutMultiplier', wintypes.DWORD),
        ('WriteTotalTimeoutConstant', wintypes.DWORD),
    ]

class OVERLAPPED(ctypes.Structure):
    _fields_ = [
        ('Internal', wintypes.PULONG),
        ('InternalHigh', wintypes.PULONG),
        ('Offset', wintypes.DWORD),
        ('OffsetHigh', wintypes.DWORD),
        ('hEvent', wintypes.HANDLE),
    ]

class COMSTAT(ctypes.Structure):
    _fields_ = [
        ('fCtsHold', wintypes.DWORD, 1),
        ('fDsrHold', wintypes.DWORD, 1),
        ('fRlsdHold', wintypes.DWORD, 1),
        ('fXoffHold', wintypes.DWORD, 1),
        ('fXoffSent', wintypes.DWORD, 1),
        ('fEof', wintypes.DWORD, 1),
        ('fTxim', wintypes.DWORD, 1),
        ('fReserved', wintypes.DWORD, 25),
        ('cbInQue', wintypes.DWORD),
        ('cbOutQue', wintypes.DWORD),
    ]

ERROR_INVALID_PARAMETER = 87
ERROR_IO_PENDING = 997

def CommTimeout(port_handle, timeout):
    cto = COMMTIMEOUTS()
    if timeout is None:
        cto.ReadIntervalTimeout = 0
        cto.ReadTotalTimeoutMultiplier = 0
        cto.ReadTotalTimeoutConstant = 0
    else:
        ms = int(timeout * 1000)
        cto.ReadIntervalTimeout = ms
        cto.ReadTotalTimeoutMultiplier = ms
        cto.ReadTotalTimeoutConstant = ms
    cto.WriteTotalTimeoutMultiplier = 0
    cto.WriteTotalTimeoutConstant = 0
    kernel32.SetCommTimeouts(port_handle, ctypes.byref(cto))