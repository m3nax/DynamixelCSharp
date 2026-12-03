namespace DynamixelCSharp.Channels
{
    /// <summary>
    /// Represents a serial channel.
    /// </summary>
    public class DynamixelSerialChannel : IDynamixelChannel
    {
        /// <summary>
        /// Maximum number of bytes accepted by <see cref="SendAsync"/>. Inclusive ceiling:
        /// <c>1024</c> is accepted, <c>1025</c> is rejected.
        /// </summary>
        internal const int MaxResponseLength = 1024;

        private readonly object comLock = new();

        private readonly SemaphoreSlim semaphore = new(1);

        private readonly TimeProvider timeProvider;

        private readonly ISerialPort serialPort;

        private int concurrencyDepth;

        private int maxConcurrencyDepth;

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
        /// <param name="timeProvider">
        /// <strong>Internal-only seam.</strong> Test-only injection of a <see cref="TimeProvider"/>; not public API.
        /// Passing <see langword="null"/> (the default) uses <see cref="TimeProvider.System"/>.
        /// </param>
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

            // Created after validation, so an invalid argument does not leak a serial port.
            this.serialPort = serialPort ?? new SerialPortAdapter();
            this.timeProvider = timeProvider ?? TimeProvider.System;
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

        /// <summary>
        /// Current number of sends inside the critical section (test-only observability seam).
        /// </summary>
        internal int ConcurrencyDepth => Volatile.Read(ref concurrencyDepth);

        /// <summary>
        /// Maximum value ever observed for <see cref="ConcurrencyDepth"/> (test-only observability seam).
        /// </summary>
        internal int MaxConcurrencyDepth => Volatile.Read(ref maxConcurrencyDepth);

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
                serialPort.Open(this.PortName, this.BaudRate, this.ReadTimeout);

                Status = DynamixelChannelStatus.Open;
            }
        }

        /// <summary>
        /// Send a command and read the response asynchronously.
        /// </summary>
        /// <remarks>
        /// <para><strong>Validation and allocation order</strong>: the command null-check, the
        /// responseLength bounds check (negative or greater than <see cref="MaxResponseLength"/>), and the
        /// pre-canceled-token check happen entirely <strong>before</strong> <c>new byte[responseLength]</c>
        /// is allocated and never reach the port. The start timestamp is pinned exactly once, immediately
        /// before the critical section (after allocation and port open, before discard+write).</para>
        /// <para><strong>Response length bound (inclusive ceiling)</strong>: <c>responseLength</c> must be
        /// in [0, <see cref="MaxResponseLength"/>]; 1024 is accepted, 1025 is rejected. 0 is allowed: discard+write
        /// happen, an empty response is returned immediately, no read and no delay.</para>
        /// <para><strong>Token wiring</strong>: a pre-canceled token throws <see cref="OperationCanceledException"/>
        /// before any port interaction. During the 1 ms empty-read delay the token is honored. The blocking
        /// <c>Read</c> itself is not cancellable.</para>
        /// <para><strong>Short-read semantics</strong>: the loop keeps reading until
        /// <c>responseLength</c> bytes have been accumulated or the cumulative deadline
        /// (<see cref="ReadTimeout"/> from the pinned start timestamp) is reached. Short reads are re-attempted.</para>
        /// <para><strong>One timeout mechanism</strong>: the cumulative TimeProvider deadline check is the
        /// single source of truth for the observable <see cref="TimeoutException"/>, thrown at
        /// cumulative <see cref="ReadTimeout"/> from the pinned start. The driver's per-chunk
        /// <see cref="TimeoutException"/> (1 ms int-ms floor) is caught and treated as an empty read.</para>
        /// <para><strong>Semaphore held across await</strong>: a <see cref="SemaphoreSlim"/> is held across
        /// <c>await</c> on the timeout/empty-read path (the full-read success path completes synchronously and
        /// never suspends); do not wrap this in <c>lock</c> (does not compile with <c>await</c>). On the real path a
        /// single-chunk reply completes synchronously; a split-chunk reply may suspend.</para>
        /// <para><strong>Internal-only TimeProvider seam</strong>: the <see cref="TimeProvider"/> is injected through
        /// the internal constructor only (test-only); it is NOT public API and <c>InternalsVisibleTo</c> is scoped
        /// to the unit-test assembly only.</para>
        /// </remarks>
        /// <param name="command">Command to send.</param>
        /// <param name="responseLength">Number of bytes to read. Must be in [0, <see cref="MaxResponseLength"/>] (inclusive).</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>The response bytes.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="command"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="responseLength"/> is negative or greater than <see cref="MaxResponseLength"/>.</exception>
        /// <exception cref="OperationCanceledException"><paramref name="cancellationToken"/> is canceled before the critical section or during a delay.</exception>
        /// <exception cref="TimeoutException">Cumulative <see cref="ReadTimeout"/> elapsed before the full response arrived.</exception>
        public async Task<byte[]> SendAsync(byte[] command, int responseLength, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(command);

            if (responseLength < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(responseLength), $"'{nameof(responseLength)}' cannot be negative.");
            }

            if (responseLength > MaxResponseLength)
            {
                throw new ArgumentOutOfRangeException(nameof(responseLength), $"'{nameof(responseLength)}' cannot exceed {MaxResponseLength}.");
            }

            cancellationToken.ThrowIfCancellationRequested();

            var response = new byte[responseLength];

            // If channel is not open then open it.
            if (Status != DynamixelChannelStatus.Open)
            {
                this.Open();
            }

            // Pin start timestamp exactly once, immediately before the critical section.
            var start = timeProvider.GetTimestamp();

            await semaphore.WaitAsync(cancellationToken).ConfigureAwait(false);

            var depth = Interlocked.Increment(ref concurrencyDepth);
            int observed;
            do
            {
                observed = Volatile.Read(ref maxConcurrencyDepth);
                if (depth <= observed)
                {
                    break;
                }
            }
            while (Interlocked.CompareExchange(ref maxConcurrencyDepth, depth, observed) != observed);

            try
            {
                // Drop bytes left over from a previous command (for example a reply that arrived
                // after a TimeoutException). Otherwise they would be returned as this command's response.
                serialPort.DiscardInBuffer();

                serialPort.Write(command, 0, command.Length);

                if (responseLength == 0)
                {
                    return response;
                }

                var bytesRead = 0;

                while (bytesRead < responseLength)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    int read;

                    try
                    {
                        read = serialPort.Read(response, bytesRead, responseLength - bytesRead);
                    }
                    catch (TimeoutException)
                    {
                        // Real driver per-chunk timeout: treated as an empty read.
                        read = 0;
                    }

                    bytesRead += read;

                    if (read == 0)
                    {
                        await Task.Delay(TimeSpan.FromMilliseconds(1), timeProvider, cancellationToken).ConfigureAwait(false);
                    }

                    if (timeProvider.GetElapsedTime(start) >= ReadTimeout)
                    {
                        throw new TimeoutException("Timeout reached while waiting for data.");
                    }
                }

                return response;
            }
            finally
            {
                Interlocked.Decrement(ref concurrencyDepth);
                semaphore.Release();
            }
        }

        /// <summary>
        /// Send a command and read the response synchronously.
        /// </summary>
        /// <remarks>
        /// Thin synchronous wrapper over <see cref="SendAsync"/>. On the real path a single-chunk reply
        /// completes synchronously; a split-chunk reply may suspend. In sync-context callers (UI/Blazor
        /// single-threaded contexts) prefer the synchronous <see cref="Send"/>.
        /// </remarks>
        /// <param name="command">Command to send.</param>
        /// <param name="responseLength">Number of bytes to read. Must be in [0, <see cref="MaxResponseLength"/>] (inclusive).</param>
        /// <returns>The response bytes.</returns>
        /// <exception cref="ArgumentNullException"><paramref name="command"/> is <see langword="null"/>.</exception>
        /// <exception cref="ArgumentOutOfRangeException"><paramref name="responseLength"/> is negative or greater than <see cref="MaxResponseLength"/>.</exception>
        /// <exception cref="TimeoutException">Cumulative <see cref="ReadTimeout"/> elapsed before the full response arrived.</exception>
        public byte[] Send(byte[] command, int responseLength) => SendAsync(command, responseLength).GetAwaiter().GetResult();

        /// <inheritdoc/>
        public void Dispose()
        {
            // Do not change this code. Put cleanup code in 'Dispose(bool disposing)' method
            Dispose(disposing: true);
            GC.SuppressFinalize(this);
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
