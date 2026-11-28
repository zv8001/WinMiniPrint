using System.Net;
using System.Net.Sockets;
using System.IO;

namespace WinMiniPrint;

internal sealed class BluetoothRfcommTransport : IDisposable
{
    private const AddressFamily BluetoothAddressFamily = (AddressFamily)32; // AF_BTH
    private const ProtocolType BluetoothRfcommProtocol = (ProtocolType)3;   // BTHPROTO_RFCOMM
    private readonly ulong _address;
    private readonly int _channel;
    private readonly Queue<PrinterFrame> _pending = new();
    private readonly PrinterFrameReader _reader = new();
    private Socket? _socket;

    public BluetoothRfcommTransport(string address, int channel = 1)
    {
        string digits = new(address.Where(Uri.IsHexDigit).ToArray());
        if (digits.Length != 12 || !ulong.TryParse(digits, System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out ulong parsedAddress))
            throw new ArgumentException("Enter a 12-digit Bluetooth MAC address.", nameof(address));
        _address = parsedAddress;
        _channel = channel;
    }

    public void Connect(TimeSpan? timeout = null)
    {
        Dispose();
        var socket = new Socket(BluetoothAddressFamily, SocketType.Stream, BluetoothRfcommProtocol);
        socket.SendTimeout = 30000;
        socket.ReceiveTimeout = (int)(timeout ?? TimeSpan.FromSeconds(10)).TotalMilliseconds;
        try
        {
            socket.Connect(new BluetoothRfcommEndPoint(_address, _channel));
        }
        catch
        {
            socket.Dispose();
            throw;
        }
        _socket = socket;
        _pending.Clear();
    }

    public void Send(ReadOnlySpan<byte> data)
    {
        Socket socket = _socket ?? throw new InvalidOperationException("Bluetooth printer is not connected.");
        byte[] payload = data.ToArray();
        int sent = 0;
        while (sent < payload.Length)
            sent += socket.Send(payload, sent, payload.Length - sent, SocketFlags.None);
    }

    public PrinterFrame ReceiveFrame(TimeSpan timeout)
    {
        Socket socket = _socket ?? throw new InvalidOperationException("Bluetooth printer is not connected.");
        DateTime deadline = DateTime.UtcNow + timeout;
        byte[] buffer = new byte[1024];
        while (_pending.Count == 0)
        {
            TimeSpan remaining = deadline - DateTime.UtcNow;
            if (remaining <= TimeSpan.Zero)
                throw new TimeoutException("No response from the printer.");
            socket.ReceiveTimeout = Math.Max(1, (int)remaining.TotalMilliseconds);
            int received;
            try
            {
                received = socket.Receive(buffer, SocketFlags.None);
            }
            catch (SocketException ex) when (ex.SocketErrorCode is SocketError.TimedOut or SocketError.WouldBlock)
            {
                throw new TimeoutException("No response from the printer.", ex);
            }
            if (received == 0)
                throw new IOException("The printer closed the Bluetooth connection.");
            foreach (PrinterFrame frame in _reader.Feed(buffer.AsSpan(0, received)))
                _pending.Enqueue(frame);
        }
        return _pending.Dequeue();
    }

    public void Dispose()
    {
        _socket?.Dispose();
        _socket = null;
        _pending.Clear();
    }

    private sealed class BluetoothRfcommEndPoint(ulong address, int channel) : EndPoint
    {
        public override AddressFamily AddressFamily => BluetoothAddressFamily;

        public override SocketAddress Serialize()
        {
            // SOCKADDR_BTH: family, 64-bit Bluetooth address, service GUID, RFCOMM channel.
            var socketAddress = new SocketAddress(BluetoothAddressFamily, 30);
            socketAddress[0] = 32;
            socketAddress[1] = 0;
            byte[] addressBytes = BitConverter.GetBytes(address);
            for (int i = 0; i < 8; i++) socketAddress[2 + i] = addressBytes[i];
            for (int i = 10; i < 26; i++) socketAddress[i] = 0;
            socketAddress[26] = (byte)channel;
            socketAddress[27] = (byte)(channel >> 8);
            socketAddress[28] = (byte)(channel >> 16);
            socketAddress[29] = (byte)(channel >> 24);
            return socketAddress;
        }

        public override EndPoint Create(SocketAddress socketAddress) => new BluetoothRfcommEndPoint(0, 1);
    }
}
