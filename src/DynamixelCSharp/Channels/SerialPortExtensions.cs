using System.Diagnostics;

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
        public static void WaitForData(this ISerialPort port, int bytesAmount, TimeSpan timeout)
        {
            // Stopwatch is monotonic: unlike DateTime.Now it is not affected by clock or DST changes.
            var stopwatch = Stopwatch.StartNew();

            while (port.BytesToRead < bytesAmount)
            {
                if (stopwatch.Elapsed > timeout)
                {
                    throw new TimeoutException("Timeout reached while waiting for data.");
                }

                using var wait = new ManualResetEventSlim(false);

                void Handler() => wait.Set();

                port.DataReceived += Handler;

                try
                {
                    // Re-check after subscribing: data that arrived between the quick-check and the
                    // subscription must not be lost.
                    if (port.BytesToRead >= bytesAmount)
                    {
                        return;
                    }

                    var remaining = timeout - stopwatch.Elapsed;

                    if (remaining <= TimeSpan.Zero)
                    {
                        throw new TimeoutException("Timeout reached while waiting for data.");
                    }

                    if (!wait.Wait(remaining))
                    {
                        throw new TimeoutException("Timeout reached while waiting for data.");
                    }
                }
                finally
                {
                    port.DataReceived -= Handler;
                }
            }
        }

        /// <summary>
        /// Asynchronously waits for a specific amount of data to be present in the read buffer.
        /// If the data is not present in the buffer within the timeout throw an <see cref="TimeoutException"/>.
        /// </summary>
        /// <param name="port">Serial port.</param>
        /// <param name="bytesAmount">Amount of bytes to wait.</param>
        /// <param name="timeout">Timeout.</param>
        /// <param name="timeProvider">Time provider used for the deadline.</param>
        /// <param name="cancellationToken">Cancellation token.</param>
        /// <param name="onWaitStarted">Optional callback invoked once the delay is registered, before the wait starts.</param>
        /// <returns>A task that completes when the data is available, or throws.</returns>
        internal static async Task WaitForDataAsync(this ISerialPort port, int bytesAmount, TimeSpan timeout, TimeProvider timeProvider, CancellationToken cancellationToken, Action? onWaitStarted = null)
        {
            // Capture the entry timestamp once so the total wait is bounded by exactly timeout,
            // never extended by partial-data arrivals on re-entry.
            cancellationToken.ThrowIfCancellationRequested();
            var startTimestamp = timeProvider.GetTimestamp();
            bool hookFired = false;

            while (port.BytesToRead < bytesAmount)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var waitTaskSource = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

                void Handler() => waitTaskSource.TrySetResult();

                port.DataReceived += Handler;

                try
                {
                    // Re-check after subscribing: data that arrived between the quick-check and the
                    // subscription must not be lost.
                    if (port.BytesToRead >= bytesAmount)
                    {
                        return;
                    }

                    // Compute remaining at the subscribe instant relative to the single entry deadline.
                    var elapsed = timeProvider.GetElapsedTime(startTimestamp);
                    var remaining = timeout - elapsed;

                    if (remaining <= TimeSpan.Zero)
                    {
                        throw new TimeoutException("Timeout reached while waiting for data.");
                    }

                    // Create the delay synchronously, before the hook fires, so the fake-clock timer
                    // is already pending when the test wakes up from the hook signal.
                    var delayTask = Task.Delay(remaining, timeProvider, cancellationToken);

                    // Fire the hook AFTER the delay is registered (before the await), once.
                    if (!hookFired)
                    {
                        hookFired = true;
                        onWaitStarted?.Invoke();
                    }

                    var completed = await Task.WhenAny(delayTask, waitTaskSource.Task).ConfigureAwait(false);

                    if (completed == delayTask)
                    {
                        // Timer expired.
                        cancellationToken.ThrowIfCancellationRequested();
                        throw new TimeoutException("Timeout reached while waiting for data.");
                    }

                    // Event arrived: loop back to the quick-check.
                }
                finally
                {
                    port.DataReceived -= Handler;
                }
            }
        }
    }
}
