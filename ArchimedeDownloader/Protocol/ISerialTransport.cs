using System.IO.Ports;
using ArchiLog.Localization;

namespace ArchiLog.Protocol;

public interface ISerialTransport : IDisposable
{
    void Open(string portName, int baudRate, int readTimeoutMs, bool dtrEnable, bool rtsEnable);
    void SetBaudRate(int baudRate);
    void PurgeInput();
    void PurgeAll();
    void Write(byte[] buffer, int offset, int count);
    void ReadExact(byte[] buffer, int offset, int count, CancellationToken cancellationToken);
    void Sleep(int milliseconds, CancellationToken cancellationToken);
}

public sealed class SerialPortTransport : ISerialTransport
{
    private SerialPort? _port;

    public void Open(string portName, int baudRate, int readTimeoutMs, bool dtrEnable, bool rtsEnable)
    {
        _port?.Dispose();
        _port = new SerialPort(portName, baudRate, Parity.None, 8, StopBits.One)
        {
            Handshake = Handshake.None,
            ReadTimeout = readTimeoutMs,
            WriteTimeout = readTimeoutMs,
            DtrEnable = dtrEnable,
            RtsEnable = rtsEnable
        };
        _port.Open();
    }

    public void SetBaudRate(int baudRate)
    {
        EnsureOpen();
        _port!.BaudRate = baudRate;
    }

    public void PurgeInput()
    {
        if (_port is { IsOpen: true })
        {
            _port.DiscardInBuffer();
        }
    }

    public void PurgeAll()
    {
        if (_port is { IsOpen: true })
        {
            _port.DiscardInBuffer();
            _port.DiscardOutBuffer();
        }
    }

    public void Write(byte[] buffer, int offset, int count)
    {
        EnsureOpen();
        _port!.Write(buffer, offset, count);
    }

    public void ReadExact(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        EnsureOpen();
        int totalRead = 0;
        while (totalRead < count)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int read = _port!.Read(buffer, offset + totalRead, count - totalRead);
            if (read <= 0)
            {
                throw new TimeoutException(AppStrings.Instance.NoDataReceivedError);
            }
            totalRead += read;
        }
    }

    public void Sleep(int milliseconds, CancellationToken cancellationToken)
    {
        if (cancellationToken.WaitHandle.WaitOne(milliseconds))
        {
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    private void EnsureOpen()
    {
        if (_port is not { IsOpen: true })
        {
            throw new InvalidOperationException(AppStrings.Instance.PortNotOpenError);
        }
    }

    public void Dispose()
    {
        if (_port is not null)
        {
            try
            {
                if (_port.IsOpen)
                {
                    _port.Close();
                }
            }
            catch
            {
                // Ignore errors while closing serial port
            }
            _port.Dispose();
            _port = null;
        }
    }
}
