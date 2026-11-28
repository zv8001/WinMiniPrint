using System.IO;
using System.Net.Sockets;
using System.Text;

namespace WinMiniPrint;

internal sealed class PrinterClient : IDisposable
{
    private const int StatusPollMilliseconds = 2000;
    private readonly BluetoothRfcommTransport _transport;
    private int _mtu;
    private bool _connected;

    public PrinterClient(string address) => _transport = new BluetoothRfcommTransport(address);

    public void Connect()
    {
        _transport.Connect();
        try
        {
            PrinterFrame session = Request(PrinterCommand.StartSession);
            _mtu = (session.Payload[3] << 8) | session.Payload[4];
            _connected = true;
        }
        catch
        {
            _transport.Dispose();
            throw;
        }
    }

    public PrinterInfo GetInfo()
    {
        PrinterFrame frame = Request(PrinterCommand.GetInfo);
        byte[] p = frame.Payload;
        string address = string.Join(":", p.Take(6).Select(b => b.ToString("X2")));
        int serialLength = Math.Min((int)p[6], 18);
        string serial = Encoding.UTF8.GetString(p, 7, serialLength);
        int modelLengthIndex = Math.Min(7 + serialLength, p.Length - 1);
        int modelLength = Math.Min(p[modelLengthIndex], Math.Max(0, p.Length - modelLengthIndex - 1));
        string model = Encoding.UTF8.GetString(p, modelLengthIndex + 1, modelLength);
        return new PrinterInfo(model, serial, address, frame.DeviceCode);
    }

    public PrinterStatus GetStatus() => PrinterStatus.FromFrame(Request(PrinterCommand.Status));

    public PrinterSettings GetSettings()
    {
        byte[] p = Request(PrinterCommand.Setting).Payload;
        return new PrinterSettings(p[0], $"{p[1]}.{p[2]}.{p[3]}", $"0.0.{p[5]}",
            (p[6] << 8) | p[7]);
    }

    public void PrintJpeg(byte[] jpeg, Action<string, int>? progress = null,
        TimeSpan? printTimeout = null)
    {
        if (!_connected)
            throw new InvalidOperationException("Printer session is not open.");

        WaitUntilReady(progress, TimeSpan.FromSeconds(90));
        progress?.Invoke("Announcing photo", 0);
        _transport.Send(PrinterProtocol.PrintReady(jpeg.Length));
        PrinterFrame ready = WaitForCommand(PrinterCommand.PrintReady, TimeSpan.FromSeconds(5));
        EnsureSuccess(ready, "Print was refused");

        int chunkSize = _mtu > 0 ? Math.Min(_mtu, PrinterProtocol.MaxChunkSize) : PrinterProtocol.DefaultChunkSize;
        chunkSize = Math.Max(1, chunkSize);
        for (int offset = 0; offset < jpeg.Length; offset += chunkSize)
        {
            int count = Math.Min(chunkSize, jpeg.Length - offset);
            _transport.Send(jpeg.AsSpan(offset, count));
            progress?.Invoke("Sending photo", Math.Min(100, (offset + count) * 100 / jpeg.Length));
        }

        PrinterFrame ack = WaitForCommand(PrinterCommand.PrintReceiveDataAck, TimeSpan.FromSeconds(30));
        EnsureSuccess(ack, "Printer rejected the photo data");
        FollowPrint(progress, printTimeout ?? TimeSpan.FromMinutes(4));
    }

    private void WaitUntilReady(Action<string, int>? progress, TimeSpan timeout)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            PrinterStatus status = GetStatus();
            if ((status.QueueFlags & 8) != 0)
            {
                progress?.Invoke("Printer is reading the smart sheet", 0);
                if (DateTime.UtcNow >= deadline)
                    throw new TimeoutException("The printer is taking too long to read the smart sheet.");
                Thread.Sleep(StatusPollMilliseconds);
                continue;
            }

            if (status.BlockingReason is string reason)
                throw new InvalidOperationException(reason);
            return;
        }
    }

    private void FollowPrint(Action<string, int>? progress, TimeSpan timeout)
    {
        DateTime startedAt = DateTime.UtcNow;
        DateTime deadline = startedAt + timeout;
        bool started = false;
        PrinterStatus? last = null;
        while (DateTime.UtcNow < deadline)
        {
            Thread.Sleep(StatusPollMilliseconds);
            PrinterStatus status;
            try
            {
                status = GetStatus();
            }
            catch (Exception ex) when (ex is IOException or SocketException or TimeoutException)
            {
                if (last is not null && last.Progress >= 100)
                    return; // The printer can close Bluetooth just after completing a job.
                throw;
            }

            last = status;
            if (status.QueueStatus == 0x10)
                throw new InvalidOperationException("The printer reports a paper jam.");
            if (status.Error >= 0x21)
                throw new InvalidOperationException($"Print error: {PrinterProtocol.ErrorName(status.Error)}");

            if (status.QueueStatus is 0x01 or 0x04)
            {
                started = true;
                progress?.Invoke(status.QueueStatus == 0x01 ? "Preparing print" : "Printing",
                    Math.Clamp(status.Progress, 0, 100));
            }
            else if (status.QueueStatus == 0x00 && (started || status.Progress >= 100))
            {
                progress?.Invoke("Print complete", 100);
                return;
            }
            else if (status.QueueStatus == 0x00 && DateTime.UtcNow - startedAt > TimeSpan.FromSeconds(30))
            {
                throw new TimeoutException("The printer stayed ready; the print did not start.");
            }
        }
        throw new TimeoutException("Timed out waiting for the printer to finish.");
    }

    private PrinterFrame Request(PrinterCommand command, ReadOnlySpan<byte> payload = default, bool write = false)
    {
        byte[] request = PrinterProtocol.BuildCommand(command, payload, write);
        _transport.Send(request);
        return WaitForCommand(command, TimeSpan.FromSeconds(5));
    }

    private PrinterFrame WaitForCommand(PrinterCommand command, TimeSpan timeout)
    {
        DateTime deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            TimeSpan remaining = deadline - DateTime.UtcNow;
            PrinterFrame frame = _transport.ReceiveFrame(remaining);
            if (frame.Command == (ushort)command)
                return frame;
        }
        throw new TimeoutException($"No response for {command}.");
    }

    private static void EnsureSuccess(PrinterFrame frame, string context)
    {
        if (frame.Status != 0)
            throw new InvalidOperationException($"{context}: {PrinterProtocol.ErrorName(frame.Status)}");
    }

    public void Dispose() => _transport.Dispose();
}
