namespace DynamixelCSharp.Channels
{
    /// <summary>
    /// Represents a serial channel.
    /// </summary>
    public class DynamixelSerialChannel : IDynamixelChannel
    {
        /// <summary>
        /// Upper bound on the response length accepted by <see cref="Send"/> and <see cref="SendAsync"/>.
        /// </summary>
        internal const int MaxResponseLength = 256;

        /// <summary>
        /// Lock object for read/write operations.
        /// </summary>
        private readonly object comLock = new();

        /// <summary>
        /// Serial port used for communication.
        /// </summary>
        private readonly ISerialPort serialPort;

        private readonly TimeProvider timeProvider;

        private readonly SemaphoreSlim semaphore = new(1, 1);

        private bool disposedValue;

        /// <summary>
        /// Create a new serial channel.
        /// </summary>
        /// <param name="portName">Name of serial port.</param>
        /// <param name="baudRate">Baud rate of serial port.</param>
        /// <exception cref="NotImplementedException"></exception>
        public DynamixelSerialChannel(string portName, int baudRate)
            : this(portName, baudRate, TimeSpan.FromMilliseconds(50))
        {
        }

        /// <summary>
        /// Create a new serial channel.
        /// </summary>
        /// <param name="portName">Name of serial port.</param>
        /// <param name="baudRate">Baud rate of serial port.</param>
        /// <param name="readTimeout">Read timeout.</param>
        /// <exception cref="NotImplementedException"></exception>
        public DynamixelSerialChannel(string portName, int baudRate, TimeSpan readTimeout)
            : this(portName, baudRate, readTimeout, serialPort: null)
        {
        }

        /// <summary>
        /// Create a new serial channel that communicates through the given serial port.
        /// </summary>
        /// <param name="portName">Name of serial port.</param>
        /// <param name="baudRate">Baud rate of serial port.</param>
        /// <param name="readTimeout">Read timeout.</param>
        /// <param name="serialPort">Serial port to use, or <see langword="null"/> to use a <see cref="System.IO.Ports.SerialPort"/>.</param>
        /// <param name="timeProvider">Time provider used for the asynchronous wait; defaults to <see cref="TimeProvider.System"/>.</param>
        internal DynamixelSerialChannel(string portName, int baudRate, TimeSpan readTimeout, ISerialPort? serialPort, TimeProvider? timeProvider = null)
        {
            if (string.IsNullOrWhiteSpace(portName))
            {
                throw new ArgumentException($"'{nameof(portName)}' cannot be null or whitespace.", nameof(portName));
            }

            if (baudRate <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(baudRate), $"'{nameof(baudRate)}' cannot be less or equal to zero.");
            }

            if (readTimeout <= TimeSpan.Zero)
            {
                throw new ArgumentOutOfRangeException(nameof(readTimeout), $"'{nameof(readTimeout)}' cannot be less or equal to zero.");
            }

            PortName = portName;
            BaudRate = baudRate;
            ReadTimeout = readTimeout;
            this.timeProvider = timeProvider ?? TimeProvider.System;

            // Created after validation, so an invalid argument does not leak a serial port.
            this.serialPort = serialPort ?? new SerialPortAdapter();
        }

        /// <inheritdoc/>
        public DynamixelChannelStatus Status { get; protected set; }

        /// <summary>
        /// Serial port name.
        /// </summary>
        public string PortName { get; }

        /// <summary>
        /// Serial port baud rate.
        /// </summary>
        public int BaudRate { get; }

        /// <summary>
        /// Read timeout.
        /// </summary>
        public TimeSpan ReadTimeout { get; }

        /// <inheritdoc/>
        public void Close()
        {
            if (Status == DynamixelChannelStatus.Open)
            {
                lock (comLock)
                {
                    serialPort.Close();

                    Status = DynamixelChannelStatus.Closed;
                }
            }
        }

        /// <inheritdoc/>
        public void Open()
        {
            if (Status == DynamixelChannelStatus.Open)
            {
                return;
            }

            lock (comLock)
            {
                serialPort.Open(this.PortName, this.BaudRate);

                Status = DynamixelChannelStatus.Open;
            }
        }

        /// <inheritdoc/>
        public byte[] Send(byte[] command, int responseLength)
        {
            ArgumentNullException.ThrowIfNull(command);

            if (responseLength < 0 || responseLength > MaxResponseLength)
            {
                throw new ArgumentOutOfRangeException(nameof(responseLength), $"'{nameof(responseLength)}' must be between 0 and {MaxResponseLength}.");
            }

            // If channel is not open then open it.
            if (Status != DynamixelChannelStatus.Open)
            {
                this.Open();
            }

            lock (comLock)
            {
                // Drop bytes left over from a previous command (for example a reply that arrived
                // after a TimeoutException). Otherwise they would be returned as this command's response.
                serialPort.DiscardInBuffer();

                this.serialPort.Write(command, 0, command.Length);

                serialPort.WaitForData(responseLength, this.ReadTimeout);

                // The buffer is constructed only after the wait completes, so no partial or
                // garbage response is returned on timeout.
                var response = new byte[responseLength];
                serialPort.Read(response, 0, responseLength);

                return response;
            }
        }

        /// <summary>
        /// Send a command asynchronously and read the response.
        /// </summary>
        /// <remarks>
        /// <para>
        /// <strong>Non-exclusion warning:</strong> <see cref="Send"/> and <see cref="SendAsync"/> on the same channel
        /// must NOT be called concurrently. Concurrent async callers are serialized internally via a
        /// <see cref="SemaphoreSlim"/>, but sync and async callers are NOT mutually exclusive: a sync <see cref="Send"/>
        /// holding the channel lock and an async <see cref="SendAsync"/> holding the semaphore may proceed concurrently.
        /// </para>
        /// <para>
        /// <paramref name="responseLength"/> is bounded to a maximum of 256 bytes; values less than 0 or greater than 256
        /// throw <see cref="ArgumentOutOfRangeException"/> before any I/O or allocation happens.
        /// </para>
        /// <para>
        /// If <paramref name="cancellationToken"/> is already cancelled when this method is called, no I/O is performed
        /// (nothing is opened, discarded or written) and <see cref="OperationCanceledException"/> is thrown.
        /// On cancellation or timeout, no response buffer is returned.
        /// </para>
        /// </remarks>
        /// <param name="command">Command to send.</param>
        /// <param name="responseLength">Number of bytes returned by the command (0..256).</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The response bytes; never returned on cancellation or timeout.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="command"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="responseLength"/> is less than 0 or greater than 256.</exception>
        /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> was cancelled.</exception>
        /// <exception cref="TimeoutException">The response did not arrive within <see cref="ReadTimeout"/>.</exception>
        public Task<byte[]> SendAsync(byte[] command, int responseLength, CancellationToken cancellationToken = default)
            => SendAsyncCore(command, responseLength, cancellationToken, onWaitStarted: null);

        /// <inheritdoc/>
        public void Dispose()
        {
            // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
        }

        /// <summary>
        /// Send a command asynchronously and read the response, with an internal hook.
        /// </summary>
        /// <param name="command">Command to send.</param>
        /// <param name="responseLength">Number of bytes returned by the command.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <param name="onWaitStarted">Optional hook invoked once the wait delay is registered, before the wait starts.</param>
        /// <returns>The response bytes; never returned on cancellation or timeout.</returns>
#pragma warning disable CA1068 // CancellationToken is intentionally the 3rd parameter; the hook is the last parameter.
        internal async Task<byte[]> SendAsyncCore(byte[] command, int responseLength, CancellationToken cancellationToken, Action? onWaitStarted)
#pragma warning restore CA1068
        {
            ArgumentNullException.ThrowIfNull(command);

            if (responseLength < 0 || responseLength > MaxResponseLength)
            {
                throw new ArgumentOutOfRangeException(nameof(responseLength), $"'{nameof(responseLength)}' must be between 0 and {MaxResponseLength}.");
            }

            // Pre-cancelled token: throw before any Open/Write/DiscardInBuffer.
            cancellationToken.ThrowIfCancellationRequested();

            // If channel is not open then open it.
            if (Status != DynamixelChannelStatus.Open)
            {
                this.Open();
            }

            await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);

            try
            {
                // Drop bytes left over from a previous command (for example a reply that arrived
                // after a TimeoutException). Otherwise they would be returned as this command's response.
                serialPort.DiscardInBuffer();

                this.serialPort.Write(command, 0, command.Length);

                await serialPort.WaitForDataAsync(responseLength, this.ReadTimeout, timeProvider, cancellationToken, onWaitStarted).ConfigureAwait(false);

                // The buffer is constructed only after the wait completes and Read runs, so no
                // partial or garbage response is returned on cancellation or timeout.
                var response = new byte[responseLength];
                serialPort.Read(response, 0, responseLength);

                return response;
            }
            finally
            {
                semaphore.Release();
            }
        }

        /// <summary>
        /// Dispose the serial port.
        /// </summary>
        /// <param name="disposing"></param>
        protected virtual void Dispose(bool disposing)
        {
            if (!disposedValue)
            {
                if (disposing)
                {
                    this.Close();
                    serialPort.Dispose();
                    semaphore.Dispose();
                }

                disposedValue = true;
            }
        }
    }
}
