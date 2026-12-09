namespace DynamixelCSharp.Channels
{
    internal static class SerialPortExtensions
    {
        /// <summary>
        /// Waits for a specific amount of data to be present in the read buffer.
        /// If the data is not present in the buffer within the timeout throw an <see cref="TimeoutException"/>.
        /// </summary>
        /// <param name="port">Serial port.</param>
        /// <param name="bytesAmount">Amount of bytes to wait.</param>
        /// <param name="timeout">Timeout.</param>
        /// <param name="timeProvider">Time provider used for the wait.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <returns>A task that completes when the data is present.</returns>
        public static async Task WaitForDataAsync(this ISerialPort port, int bytesAmount, TimeSpan timeout, TimeProvider timeProvider, CancellationToken cancellationToken = default)
        {
            var start = timeProvider.GetTimestamp();

            while (port.BytesToRead < bytesAmount)
            {
                var elapsed = timeProvider.GetElapsedTime(start);
                if (elapsed >= timeout)
                {
                    throw new TimeoutException("Timeout reached while waiting for data.");
                }

                await Task.Delay(TimeSpan.FromMilliseconds(1), timeProvider, cancellationToken).ConfigureAwait(false);
            }
        }
    }
}
