using DynamixelCSharp.Channels;

namespace DynamixelCSharp.UnitTest.Channels
{
    /// <summary>
    /// In-memory <see cref="ISerialPort"/> used to test channels without hardware.
    /// </summary>
    internal sealed class FakeSerialPort : ISerialPort
    {
        private readonly Func<int>? bytesToRead;
        private readonly byte[] response;
        private readonly Queue<byte> buffer = new();
        private int inFlight;
        private int maxInFlight;

        private Func<int>? programmedBytesToRead;

        /// <summary>
        /// Create a new fake serial port in buffered mode: bytes enqueued with
        /// <see cref="EnqueueResponse"/> are returned by <see cref="Read"/> and
        /// counted by <see cref="BytesToRead"/>.
        /// </summary>
        public FakeSerialPort()
        {
            this.response = [];
        }

        /// <summary>
        /// Create a new fake serial port.
        /// </summary>
        /// <param name="bytesToRead">Function returning the number of bytes available in the read buffer.</param>
        /// <param name="response">Bytes returned by <see cref="Read"/>.</param>
        public FakeSerialPort(Func<int> bytesToRead, byte[]? response = null)
        {
            this.bytesToRead = bytesToRead;
            this.response = response ?? [];
        }

        /// <inheritdoc/>
        public event Action? DataReceived;

        /// <summary>
        /// Maximum number of <see cref="DiscardInBuffer"/>..<see cref="Read"/> spans observed concurrently.
        /// </summary>
        public int MaxInFlight => maxInFlight;

        /// <inheritdoc/>
        public int BytesToRead
        {
            get
            {
                if (programmedBytesToRead is not null)
                {
                    return programmedBytesToRead();
                }

                return bytesToRead?.Invoke() ?? buffer.Count;
            }
        }

        /// <summary>
        /// Bytes passed to the last <see cref="Write"/> call.
        /// </summary>
        public byte[] Written { get; private set; } = [];

        /// <summary>
        /// Invoked at the end of <see cref="Write"/> with the written bytes,
        /// so a test can enqueue the reply to a command.
        /// </summary>
        public Action<byte[]>? OnWrite { get; set; }

        /// <summary>
        /// Number of times <see cref="DiscardInBuffer"/> has been called.
        /// </summary>
        public int DiscardInBufferCalls { get; private set; }

        /// <summary>
        /// Number of times <see cref="Open"/> has been called.
        /// </summary>
        public int OpenCalls { get; private set; }

        /// <summary>
        /// Number of times <see cref="Close"/> has been called.
        /// </summary>
        public int CloseCalls { get; private set; }

        /// <summary>
        /// Append bytes to the read buffer (buffered mode).
        /// Raises <see cref="DataReceived"/> synchronously after buffering.
        /// </summary>
        /// <param name="bytes">Bytes to enqueue.</param>
        public void EnqueueResponse(byte[] bytes)
        {
            foreach (var b in bytes)
            {
                buffer.Enqueue(b);
            }

            RaiseDataReceived();
        }

        /// <summary>
        /// Raise the <see cref="DataReceived"/> event without buffering any bytes.
        /// </summary>
        public void RaiseDataReceived()
        {
            DataReceived?.Invoke();
        }

        /// <summary>
        /// Replace the programmed bytes-to-read lambda (buffered mode is used when null).
        /// </summary>
        public void SetBytesToRead(Func<int>? bytesToRead) => programmedBytesToRead = bytesToRead;

        /// <inheritdoc/>
        public void DiscardInBuffer()
        {
            DiscardInBufferCalls++;
            var current = Interlocked.Increment(ref inFlight);
            var max = maxInFlight;
            while (current > max)
            {
                if (Interlocked.CompareExchange(ref maxInFlight, current, max) == max)
                {
                    break;
                }

                max = maxInFlight;
            }

            buffer.Clear();
        }

        /// <inheritdoc/>
        public void Open(string portName, int baudRate)
        {
            OpenCalls++;
        }

        /// <inheritdoc/>
        public void Close()
        {
            CloseCalls++;
        }

        /// <inheritdoc/>
        public void Write(byte[] buffer, int offset, int count)
        {
            Written = buffer[offset..(offset + count)];
            OnWrite?.Invoke(Written);
        }

        /// <inheritdoc/>
        public int Read(byte[] buffer, int offset, int count)
        {
            int read;
            if (bytesToRead != null)
            {
                read = Math.Min(count, response.Length);
                Array.Copy(response, 0, buffer, offset, read);
            }
            else
            {
                read = Math.Min(count, this.buffer.Count);
                for (var i = 0; i < read; i++)
                {
                    buffer[offset + i] = this.buffer.Dequeue();
                }
            }

            Interlocked.Decrement(ref inFlight);
            return read;
        }

        /// <inheritdoc/>
        public void Dispose()
        {
        }
    }
}
