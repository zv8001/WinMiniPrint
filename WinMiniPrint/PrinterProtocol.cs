using System.Buffers.Binary;
using System.IO;
using System.Text;

namespace WinMiniPrint;

internal enum PrinterCommand : ushort
{
    StartSession = 0x0000,
    Status = 0x0101,
    GetInfo = 0x0102,
    Setting = 0x0103,
    PrintReady = 0x0301,
    PrintReceiveDataAck = 0x0302,
}

internal readonly record struct PrinterFrame(ushort DeviceType, byte DeviceCode, ushort Command,
    byte Status, byte[] Payload)
{
    public const int Length = 34;

    public static PrinterFrame Parse(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != Length || bytes[0] != 0x43 || bytes[1] != 0xF0)
            throw new InvalidDataException("Invalid printer response frame.");

        return new PrinterFrame(BinaryPrimitives.ReadUInt16BigEndian(bytes[2..4]), bytes[4],
            BinaryPrimitives.ReadUInt16BigEndian(bytes[5..7]),
            bytes[7], bytes[8..].ToArray());
    }
}

internal static class PrinterProtocol
{
    public const int PayloadLength = 26;
    public const int DefaultChunkSize = 650;
    public const int MaxChunkSize = 4096;

    public static byte[] BuildCommand(PrinterCommand command, ReadOnlySpan<byte> payload = default, bool write = false)
    {
        if (payload.Length > PayloadLength)
            throw new ArgumentOutOfRangeException(nameof(payload), "Printer payloads are limited to 26 bytes.");

        var frame = new byte[PrinterFrame.Length];
        frame[0] = 0x43;
        frame[1] = 0x0F;
        frame[2] = command == PrinterCommand.StartSession ? (byte)0xFF : (byte)0x00;
        frame[3] = command == PrinterCommand.StartSession ? (byte)0xFF : (byte)0x01;
        frame[4] = command == PrinterCommand.StartSession ? (byte)0xFF : (byte)0x20;
        BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(5, 2), (ushort)command);
        frame[7] = write ? (byte)1 : (byte)0;
        payload.CopyTo(frame.AsSpan(8));
        return frame;
    }

    public static byte[] PrintReady(int jpegSize)
    {
        Span<byte> payload = stackalloc byte[6];
        BinaryPrimitives.WriteUInt32BigEndian(payload[..4], checked((uint)jpegSize));
        payload[4] = 1;
        payload[5] = 1;
        return BuildCommand(PrinterCommand.PrintReady, payload);
    }

    public static string ErrorName(byte code) => code switch
    {
        0x00 => "NO_ERROR",
        0x11 => "BUSY",
        0x12 => "HIGH_TEMPERATURE",
        0x13 => "LOW_TEMPERATURE",
        0x14 => "BATTERY_TOO_LOW",
        0x15 => "OPEN_COVER",
        0x16 => "PAPER_EMPTY",
        0x17 => "WRONG_SMART_SHEET",
        0x21 => "PRINT_DATA_ERROR",
        0x22 => "PRINT_OPEN_COVER",
        0x23 => "PRINT_PAPER_EMPTY",
        0x24 => "PRINT_WRONG_SMART_SHEET",
        0x25 => "CAMERA_WRITE_ERROR",
        _ => $"UNKNOWN_0x{code:X2}",
    };

    public static string DecodeText(ReadOnlySpan<byte> data) => Encoding.UTF8.GetString(data).TrimEnd('\0');
}

internal sealed class PrinterFrameReader
{
    private readonly List<byte> _buffer = [];

    public IEnumerable<PrinterFrame> Feed(ReadOnlySpan<byte> bytes)
    {
        foreach (byte value in bytes)
            _buffer.Add(value);

        var frames = new List<PrinterFrame>();
        while (true)
        {
            int start = -1;
            for (int i = 0; i + 1 < _buffer.Count; i++)
            {
                if (_buffer[i] == 0x43 && _buffer[i + 1] == 0xF0)
                {
                    start = i;
                    break;
                }
            }

            if (start < 0)
            {
                byte keep = _buffer.Count > 0 && _buffer[^1] == 0x43 ? (byte)0x43 : (byte)0;
                _buffer.Clear();
                if (keep != 0)
                    _buffer.Add(keep);
                break;
            }

            if (start > 0)
                _buffer.RemoveRange(0, start);
            if (_buffer.Count < PrinterFrame.Length)
                break;

            frames.Add(PrinterFrame.Parse(_buffer.GetRange(0, PrinterFrame.Length).ToArray()));
            _buffer.RemoveRange(0, PrinterFrame.Length);
        }
        return frames;
    }
}

internal sealed record PrinterPower(int Battery, bool OnMains);
internal sealed record PrinterInfo(string Model, string Serial, string Address, byte ProductCode);
internal sealed record PrinterSettings(byte AutoPowerOff, string Firmware, string TmdVersion, int PhotosPrinted);
internal sealed record PrinterStatus(PrinterPower Power, byte Error, byte QueueStatus, ushort QueueFlags, int Progress)
{
    public string QueueName => QueueStatus switch
    {
        0x00 => "READY",
        0x01 => "PRINT_PREPARATION",
        0x04 => "PRINT_PRINTING",
        0x10 => "PAPER_JAM",
        0xF0 => "TRANSIENT_ERROR",
        0xF1 => "RECOVERABLE_ERROR",
        _ => $"UNKNOWN_0x{QueueStatus:X2}",
    };

    public string? BlockingReason
    {
        get
        {
            if ((QueueFlags & 1) != 0) return "Cover open";
            if ((QueueFlags & 2) != 0) return "Out of paper";
            if ((QueueFlags & 4) != 0) return "Wrong paper";
            if ((QueueFlags & 16) != 0) return "Smart sheet error";
            if (Error != 0) return PrinterProtocol.ErrorName(Error);
            if (QueueStatus != 0) return $"Printer busy ({QueueName})";
            return null;
        }
    }

    public static PrinterStatus FromFrame(PrinterFrame frame)
    {
        byte[] p = frame.Payload;
        int word = (p[0] << 8) | p[1];
        return new PrinterStatus(new PrinterPower(word & 0x7F, (word & 0x80) != 0), p[2], p[3],
            (ushort)((p[4] << 8) | p[5]), unchecked((sbyte)p[6]));
    }
}
