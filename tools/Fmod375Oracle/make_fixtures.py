"""Writes the synthetic (CC0) audio fixtures used by the FMOD 3.75 parity scripts.

usage: python make_fixtures.py OUTPUT_DIR [sndfile.dll]
The optional libsndfile path also writes tone.mp3 (libsndfile 1.2.2 encodes MPEG Layer III through LAME).
The module fixtures (song.mod/.s3m/.xm/.it) and tone.ogg are committed as they are.
"""
import ctypes
import math
import os
import struct
import sys


def tone(rate, seconds, frequency, amplitude=0.5):
    return [amplitude * math.sin(2 * math.pi * frequency * i / rate) for i in range(int(rate * seconds))]


def wave(path, channels, rate, bits, frames):
    data = bytearray()
    for frame in frames:
        for value in (frame if isinstance(frame, tuple) else (frame,) * channels):
            if bits == 8:
                data.append(max(0, min(255, int(round(value * 127)) + 128)))
            else:
                data += struct.pack('<h', max(-32768, min(32767, int(round(value * 32767)))))
    block = channels * bits // 8
    header = b'RIFF' + struct.pack('<I', 36 + len(data)) + b'WAVEfmt ' + struct.pack(
        '<IHHIIHH', 16, 1, channels, rate, rate * block, block, bits) + b'data' + struct.pack('<I', len(data))
    with open(path, 'wb') as f:
        f.write(header + data)


def midi(path):
    # One track: 120 BPM, C4 for one beat then E4 for one beat on channel 0 (program 0).
    events = bytes([0x00, 0xC0, 0x00, 0x00, 0x90, 60, 100, 0x83, 0x60, 0x80, 60, 0, 0x00, 0x90, 64, 100,
                    0x83, 0x60, 0x80, 64, 0, 0x00, 0xFF, 0x2F, 0x00])
    tempo = bytes([0x00, 0xFF, 0x51, 0x03, 0x07, 0xA1, 0x20])
    track = tempo + events
    with open(path, 'wb') as f:
        f.write(b'MThd' + struct.pack('>IHHH', 6, 0, 1, 480) + b'MTrk' + struct.pack('>I', len(track)) + track)


def mp3(path, sndfile, rate, frames):
    lib = ctypes.CDLL(sndfile)

    class Info(ctypes.Structure):
        _fields_ = [('frames', ctypes.c_int64), ('samplerate', ctypes.c_int), ('channels', ctypes.c_int),
                    ('format', ctypes.c_int), ('sections', ctypes.c_int), ('seekable', ctypes.c_int)]

    info = Info(0, rate, 1, 0x230000 | 0x0082, 0, 0)  # SF_FORMAT_MPEG | SF_FORMAT_MPEG_LAYER_III
    lib.sf_open.restype = ctypes.c_void_p
    handle = lib.sf_open(path.encode(), 0x20, ctypes.byref(info))  # SFM_WRITE
    if not handle:
        raise RuntimeError('sf_open failed')
    samples = (ctypes.c_float * len(frames))(*frames)
    lib.sf_writef_float.argtypes = [ctypes.c_void_p, ctypes.c_void_p, ctypes.c_int64]
    lib.sf_writef_float(handle, samples, len(frames))
    lib.sf_close.argtypes = [ctypes.c_void_p]
    lib.sf_close(handle)


def main():
    out = sys.argv[1]
    os.makedirs(out, exist_ok=True)
    wave(os.path.join(out, 'tone22k-mono16.wav'), 1, 22050, 16, tone(22050, 1.0, 441))
    wave(os.path.join(out, 'tone44k-stereo16.wav'), 2, 44100, 16,
         [(l, r) for l, r in zip(tone(44100, 0.5, 441), tone(44100, 0.5, 882, 0.25))])
    wave(os.path.join(out, 'tone8k-mono8.wav'), 1, 8000, 8, tone(8000, 0.25, 500))
    with open(os.path.join(out, 'tone.raw'), 'wb') as f:
        f.write(b''.join(struct.pack('<h', int(v * 32767)) for v in tone(44100, 0.1, 441)))
    midi(os.path.join(out, 'song.mid'))
    if len(sys.argv) > 2:
        mp3(os.path.join(out, 'tone.mp3'), sys.argv[2], 44100, tone(44100, 1.0, 441))


if __name__ == '__main__':
    main()
