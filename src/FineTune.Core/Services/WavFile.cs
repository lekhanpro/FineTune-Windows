// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 FineTune for Windows contributors. Derived from ronitsingh10/FineTune (C) 2026 Ronit Singh.

using System.Buffers.Binary;
using System.Text;

namespace FineTune.Services;

/// <summary>RIFF/WAVE header facts needed to list recordings.</summary>
public readonly record struct WavInfo(int FormatTag, int Channels, int SampleRate, int BitsPerSample, int BlockAlign, long DataBytes)
{
    public long Frames => BlockAlign > 0 ? DataBytes / BlockAlign : 0;

    public TimeSpan Duration => SampleRate > 0 ? TimeSpan.FromSeconds((double)Frames / SampleRate) : TimeSpan.Zero;
}

/// <summary>Minimal WAV reader / 32-bit float writer (the engine's recorder writes the same layout natively).</summary>
public static class WavFile
{
    public const int FormatPcm = 1;
    public const int FormatIeeeFloat = 3;
    public const int FormatExtensible = 0xFFFE;

    /// <summary>Writes interleaved 32-bit float samples as WAVE_FORMAT_IEEE_FLOAT (fmt 18 bytes + fact chunk).</summary>
    public static void WriteFloat32(string path, int sampleRate, int channels, ReadOnlySpan<float> interleaved)
    {
        if (sampleRate <= 0) throw new ArgumentOutOfRangeException(nameof(sampleRate));
        if (channels <= 0) throw new ArgumentOutOfRangeException(nameof(channels));
        int frames = interleaved.Length / channels;
        int dataBytes = frames * channels * 4;
        int blockAlign = channels * 4;

        using var fs = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.Read);
        using var w = new BinaryWriter(fs, Encoding.ASCII, leaveOpen: false);
        w.Write("RIFF"u8);
        w.Write(4 + (8 + 18) + (8 + 4) + (8 + dataBytes));
        w.Write("WAVE"u8);
        w.Write("fmt "u8);
        w.Write(18);
        w.Write((short)FormatIeeeFloat);
        w.Write((short)channels);
        w.Write(sampleRate);
        w.Write(sampleRate * blockAlign);
        w.Write((short)blockAlign);
        w.Write((short)32);
        w.Write((short)0);
        w.Write("fact"u8);
        w.Write(4);
        w.Write(frames);
        w.Write("data"u8);
        w.Write(dataBytes);
        for (int i = 0; i < frames * channels; i++) w.Write(interleaved[i]);
    }

    /// <summary>Parses the header chunks; false for non-WAV / truncated files. A data size of 0 or 0xFFFFFFFF
    /// (recording still open) is replaced by the bytes actually present.</summary>
    public static bool TryReadInfo(string path, out WavInfo info)
    {
        info = default;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> head = stackalloc byte[12];
            if (fs.Read(head) != 12) return false;
            if (!head[..4].SequenceEqual("RIFF"u8) || !head[8..12].SequenceEqual("WAVE"u8)) return false;

            int format = 0, channels = 0, rate = 0, bits = 0, align = 0;
            bool haveFmt = false;
            Span<byte> chunk = stackalloc byte[8];
            Span<byte> fmt = stackalloc byte[16];
            while (fs.Read(chunk) == 8)
            {
                uint size = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]);
                if (chunk[..4].SequenceEqual("fmt "u8))
                {
                    if (size < 16 || fs.Read(fmt) != 16) return false;
                    format = BinaryPrimitives.ReadUInt16LittleEndian(fmt);
                    channels = BinaryPrimitives.ReadUInt16LittleEndian(fmt[2..]);
                    rate = BinaryPrimitives.ReadInt32LittleEndian(fmt[4..]);
                    align = BinaryPrimitives.ReadUInt16LittleEndian(fmt[12..]);
                    bits = BinaryPrimitives.ReadUInt16LittleEndian(fmt[14..]);
                    haveFmt = true;
                    fs.Seek(size - 16 + (size & 1), SeekOrigin.Current);
                }
                else if (chunk[..4].SequenceEqual("data"u8))
                {
                    if (!haveFmt) return false;
                    long remaining = fs.Length - fs.Position;
                    long data = size == 0 || size == uint.MaxValue || size > remaining ? remaining : size;
                    info = new WavInfo(format, channels, rate, bits, align, data);
                    return channels > 0 && rate > 0 && align > 0;
                }
                else
                {
                    fs.Seek(size + (size & 1), SeekOrigin.Current);
                }
            }
            return false;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }
}
