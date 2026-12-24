# -*- coding: utf-8 -*-
"""Minimal MJPEG-in-AVI writer (no ffmpeg needed).

Writes JPEG frames into a standard AVI container using the MJPG fourcc.
Playable in Windows Media Player, VLC, and most browsers.
"""
import struct


class AviWriter:
    def __init__(self, path, width, height, fps):
        self.path = path
        self.w = int(width)
        self.h = int(height)
        self.fps = int(fps)
        self.frames = []
        self._max = 0

    def add(self, jpeg_bytes):
        self.frames.append(jpeg_bytes)
        self._max = max(self._max, len(jpeg_bytes))

    def close(self):
        n = len(self.frames)
        if n == 0:
            raise ValueError("no frames")
        w, h = self.w, self.h
        usec = int(round(1000000.0 / self.fps))

        # ---- movi (video frames as '00dc' chunks) ----
        movi = bytearray()
        idx = bytearray()
        for fr in self.frames:
            off = 4 + len(movi)              # offset from start of 'movi' data
            idx += b'00dc' + struct.pack('<III', 0x10, off, len(fr))
            movi += b'00dc' + struct.pack('<I', len(fr)) + fr
            if len(fr) % 2:
                movi += b'\x00'

        # ---- avih: main AVI header (56 bytes) ----
        avih = struct.pack('<IIIIIIIIIIIIII',
                           usec,        # dwMicroSecPerFrame
                           0,           # dwMaxBytesPerSec
                           0,           # dwPaddingGranularity
                           0x10,        # dwFlags = AVIF_HASINDEX
                           n,           # dwTotalFrames
                           0,           # dwInitialFrames
                           1,           # dwStreams
                           self._max,   # dwSuggestedBufferSize
                           w, h,        # dwWidth, dwHeight
                           0, 0, 0, 0)  # dwReserved[4]

        # ---- strh: stream header (56 bytes) ----
        # fccType='vids', fccHandler='MJPG'
        strh = b'vids' + b'MJPG'
        strh += struct.pack('<IHHIIIIIIII',
                            0,            # dwFlags
                            0,            # wPriority
                            0,            # wLanguage
                            0,            # dwInitialFrames
                            1,            # dwScale
                            self.fps,     # dwRate  (scale=1, rate=fps)
                            0,            # dwStart
                            n,            # dwLength
                            self._max,    # dwSuggestedBufferSize
                            0xFFFFFFFF,   # dwQuality
                            0)            # dwSampleSize
        strh += struct.pack('<hhhh', 0, 0, w, h)   # rcFrame

        # ---- strf: BITMAPINFOHEADER (40 bytes) for MJPG ----
        strf = struct.pack('<IiiHHIIiiII',
                           40,            # biSize
                           w,             # biWidth
                           h,             # biHeight
                           1,             # biPlanes
                           24,            # biBitCount
                           0x47504A4D,    # biCompression = 'MJPG'
                           w * h * 3,     # biSizeImage
                           0, 0,          # biXPelsPerMeter, biYPelsPerMeter
                           0, 0)          # biClrUsed, biClrImportant

        strl = (b'LIST' + struct.pack('<I', 4 + 8 + len(strh) + 8 + len(strf)) +
                b'strl' +
                b'strh' + struct.pack('<I', len(strh)) + strh +
                b'strf' + struct.pack('<I', len(strf)) + strf)

        hdrl = (b'LIST' + struct.pack('<I', 4 + 8 + len(avih) + len(strl)) +
                b'hdrl' +
                b'avih' + struct.pack('<I', len(avih)) + avih +
                strl)

        movi_chunk = b'LIST' + struct.pack('<I', 4 + len(movi)) + b'movi' + bytes(movi)
        idx_chunk = b'idx1' + struct.pack('<I', len(idx)) + bytes(idx)

        body = b'AVI ' + hdrl + movi_chunk + idx_chunk
        riff = b'RIFF' + struct.pack('<I', len(body)) + body

        with open(self.path, 'wb') as f:
            f.write(riff)
        return len(riff)
