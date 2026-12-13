using System.IO.Ports;

namespace DynamixelCSharp.Channels
{
    /// <summary>
    /// Source abstraction for <see cref="SerialPortAdapter"/>, allowing tests to inject
    /// an event-raising fake instead of a physical serial port.
    /// </summary>
    internal interface ISerialPortSource
    {
        /// <summary>
        /// Raised when data may have arrived in the read buffer.
        /// </summary>
        event Action? DataReceived;

        /// <summary>
        /// Number of bytes available in the read buffer.
        /// </summary>
        int BytesToRead { get; }

        /// <summary>
        /// Discard all bytes currently in the read buffer.
        /// </summary>
        void DiscardInBuffer();

        /// <summary>
        /// Configure the serial port for Dynamixel communication and open it.
        /// </summary>
        void Open(string portName, int baudRate);

        /// <summary>
        /// Close the serial port.
        /// </summary>
        void Close();

        /// <summary>
        /// Write bytes to the serial port.
        /// </summary>
        void Write(byte[] buffer, int offset, int count);

        /// <summary>
        /// Read bytes from the serial port.
        /// </summary>
        /// <returns>Number of bytes read.</returns>
        int Read(byte[] buffer, int offset, int count);
    }

    /// <summary>
    /// <see cref="ISerialPort"/> implementation backed by a <see cref="SerialPort"/> (or a test-side source).
    /// </summary>
    internal sealed class SerialPortAdapter : ISerialPort
    {
        private readonly ISerialPortSource source;

        private readonly SerialPort? realSerialPort;

        private bool isOpen;

        /// <summary>
        /// Raised when data may have arrived in the read buffer.
        /// </summary>
        /// <summary>
        /// Create a new serial port adapter over the given source, or over a <see cref="SerialPort"/> when <paramref name="source"/> is <see langword="null"/>.
        /// </summary>
        /// <param name="source">Source to use, or <see langword="null"/> to use a <see cref="SerialPort"/>.</param>
        internal SerialPortAdapter(ISerialPortSource? source = null)
        {
            if (source is null)
            {
                this.realSerialPort = new SerialPort();
                this.source = new RealSerialPortSource(this.realSerialPort);
            }
            else
            {
                this.source = source;
            }
        }

        /// <summary>
        /// Raised when data may have arrived in the read buffer.
        /// </summary>
        public event Action? DataReceived;

        /// <inheritdoc/>
        public int BytesToRead => source.BytesToRead;

        /// <inheritdoc/>
        public void Open(string portName, int baudRate)
        {
            if (!isOpen)
            {
                source.DataReceived += OnDataReceived;
                isOpen = true;
            }

            source.Open(portName, baudRate);
        }

        /// <inheritdoc/>
        public void Close()
        {
            if (isOpen)
            {
                source.DataReceived -= OnDataReceived;
                isOpen = false;
            }

            source.Close();
        }

        /// <inheritdoc/>
        public void DiscardInBuffer() => source.DiscardInBuffer();

        /// <inheritdoc/>
        public void Write(byte[] buffer, int offset, int count) => source.Write(buffer, offset, count);

        /// <inheritdoc/>
        public int Read(byte[] buffer, int offset, int count) => source.Read(buffer, offset, count);

        /// <inheritdoc/>
        public void Dispose()
        {
            Close();
            realSerialPort?.Dispose();
        }

        private void OnDataReceived() => DataReceived?.Invoke();

        /// <summary>
        /// Real <see cref="SerialPort"/> backed source.
        /// </summary>
        private sealed class RealSerialPortSource : ISerialPortSource
        {
            private readonly SerialPort serialPort;

            public RealSerialPortSource(SerialPort serialPort)
            {
                this.serialPort = serialPort;
            }

            public event Action? DataReceived;

            public int BytesToRead => serialPort.BytesToRead;

            public void Open(string portName, int baudRate)
            {
                serialPort.PortName = portName;
                serialPort.BaudRate = baudRate;
                serialPort.Parity = Parity.None;
                serialPort.DataBits = 8;
                serialPort.StopBits = StopBits.One;
                serialPort.Handshake = Handshake.None;

                serialPort.DataReceived += OnDataReceived;

                serialPort.Open();
            }

            public void Close()
            {
                serialPort.DataReceived -= OnDataReceived;
                serialPort.Close();
            }

            public void DiscardInBuffer() => serialPort.DiscardInBuffer();

            public void Write(byte[] buffer, int offset, int count) => serialPort.Write(buffer, offset, count);

            public int Read(byte[] buffer, int offset, int count) => serialPort.Read(buffer, offset, count);

            private void OnDataReceived(object sender, SerialDataReceivedEventArgs e) => DataReceived?.Invoke();
        }
    }
}
