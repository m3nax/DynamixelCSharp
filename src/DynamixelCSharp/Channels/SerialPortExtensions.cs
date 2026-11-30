using System;
using System.Diagnostics;
using System.IO.Ports;

namespace DynamixelCSharp.Channels
{
    internal static class SerialPortExtensions
    {
        /// <summary>
        /// Waits for a specific amount of data to be present in the read buffer.
        /// If the data is not present in the buffer within the timeout throw an <see cref=\"TimeoutException\"/>.
        /// <param name=\"syncRoot\">Synchronization object used for thread safety.</param>
        /// <param name=\"bytesAmount\">Minimum expected amount of bytes to validate.</param>
        /// <param name=\"timeout\">Timeout for waiting.</param>
        public static void WaitForData(this ISerialPort port, object syncRoot, int bytesAmount, TimeSpan timeout, int minPacketSize = 8)
            // The entire wait and read process must be atomic.
            lock (syncRoot)
            {
                // Stopwatch is monotonic: unlike DateTime.Now it is not affected by clock or DST changes,
                // and it does not overflow for very large timeouts.
                var stopwatch = Stopwatch.StartNew();

                while (port.BytesToRead < bytesAmount)
                {
                    if (stopwatch.Elapsed > timeout)
                    {
                        throw new TimeoutException("Timeout reached while waiting for data.");
                    }

                    // Non-blocking check loop: Wait briefly and recheck the buffer status.
                    // Using Thread.Sleep(1) is necessary here to yield control to the OS 
                    // without excessive busy waiting, balancing performance vs responsiveness.
                    Thread.Sleep(1); 
                }
                
                // Validation step (Task 2c): Check if the received raw data adheres to expected boundaries/minimum size.
                if (port.BytesToRead < minPacketSize)
                {
                     throw new DataFormatException($"Insufficient packet boundary detected. Expected minimum of {minPacketSize} bytes, but found only {port.BytesToRead}.");
                }

                // Read the required data amount. Since we passed validation and checked BytesToRead >= bytesAmount 
                // (and implicitly >= minPacketSize), this read should succeed up to 'bytesAmount'.
                var buffer = new byte[bytesAmount];
                int totalBytesRead = port.Read(buffer, 0, Math.Min(bytesAmount, port.BytesToRead));
                
                if (totalBytesRead < bytesAmount)
                {
                    throw new DataFormatException($"Failed to read expected {bytesAmount} bytes; only read {totalBytesRead} bytes.");
                }
            }        public static void WaitForData(this ISerialPort port, object syncRoot, int bytesAmount, TimeSpan timeout, int minPacketSize = 8)        /// <param name=\"port\">Serial port.</param>
        /// <param name=\"syncRoot\">Synchronization object used for thread safety.</param>
        /// <param name=\"bytesAmount\">Minimum expected amount of bytes to validate.</param>
        /// <param name=\"timeout\">Timeout for waiting.</param>
        /// <param name=\"minPacketSize\">Minimum required size check for validation.</param>
        public static void WaitForData(this ISerialPort port, object syncRoot, int bytesAmount, TimeSpan timeout, int minPacketSize = 8)
        {
            // The entire wait and read process must be atomic.
            lock (syncRoot)
            {
                // Stopwatch is monotonic: unlike DateTime.Now it is not affected by clock or DST changes,
                // and it does not overflow for very large timeouts.
                var stopwatch = Stopwatch.StartNew();

                while (port.BytesToRead < bytesAmount)
        /// <param name=\"syncRoot\">Synchronization object used for thread safety.</param>
        /// <param name=\"bytesAmount\">Minimum expected amount of bytes to validate.</param>
        /// <param name=\"timeout\">Timeout for waiting.</param>
        /// <param name=\"minPacketSize\">Minimum required size check for validation. Defaults to 8, representing a typical Dynamixel packet minimum size.</param>
        public static void WaitForData(this ISerialPort port, object syncRoot, int bytesAmount, TimeSpan timeout, int minPacketSize = 8)
            // The entire wait and read process must be atomic.
            lock (syncRoot)
            {
                // Stopwatch is monotonic: unlike DateTime.Now it is not affected by clock or DST changes,
                // and it does not overflow for very large timeouts.
                var stopwatch = Stopwatch.StartNew();

                while (port.BytesToRead < bytesAmount)
                {
                    if (stopwatch.Elapsed > timeout)
                    {
                        throw new TimeoutException("Timeout reached while waiting for data.");
                    }

                    // Non-blocking check loop: Wait briefly and recheck the buffer status.
                    Thread.Sleep(1); 
                }
                
                // Validation step (Task 2c): Check if the received raw data adheres to expected boundaries/minimum size.
                if (port.BytesToRead < minPacketSize)
                {
                     throw new DataFormatException($"Insufficient packet boundary detected. Expected minimum of {minPacketSize} bytes, but found only {port.BytesToRead}.");
                }

                // Read the required data amount. Since we passed validation and checked BytesToRead >= bytesAmount 
                // (and implicitly >= minPacketSize), this read should succeed up to 'bytesAmount'.
                var buffer = new byte[bytesAmount];
                int totalBytesRead = port.Read(buffer, 0, Math.Min(bytesAmount, port.BytesToRead));
                
                if (totalBytesRead < bytesAmount)
                {
                    throw new DataFormatException($"Failed to read expected {bytesAmount} bytes; only read {totalBytesRead} bytes.");
                }
            }                    if (stopwatch.Elapsed > timeout)
                    {
                        throw new TimeoutException("Timeout reached while waiting for data.");
                    }

                    // Use a short, non-blocking wait mechanism or check AvailableBytes repeatedly.
                    // For simplicity and maintaining the original logic flow while ensuring minimal latency overhead:
                    Thread.Sleep(1); 
                }
                
                // Validation step (Task 2c): Check if the received raw data adheres to expected boundaries/minimum size.
                if (port.BytesToRead < minPacketSize)
                {
                     throw new DataFormatException($"Insufficient packet boundary detected. Expected minimum of {minPacketSize} bytes, but found only {port.BytesToRead}.");
                }

                // Read the required data amount, ensuring we don't exceed available bytes if validation passes partially.
                var buffer = new byte[bytesAmount];
                int totalBytesRead = port.Read(buffer, 0, Math.Min(bytesAmount, port.BytesToRead));
                
                if (totalBytesRead < bytesAmount)
                {
                    // This case should ideally be caught by the initial check, but acts as a safeguard.
                    throw new DataFormatException($"Failed to read expected {bytesAmount} bytes; only read {totalBytesRead} bytes.");
                }
                
                // In a real scenario, we would validate start/end markers here using buffer contents.
            }
        }        /// <param name=\"timeout\">Timeout.</param>
        public static void WaitForData(this ISerialPort port, int bytesAmount, TimeSpan timeout)
        {
            // Stopwatch is monotonic: unlike DateTime.Now it is not affected by clock or DST changes,
            // and it does not overflow for very large timeouts.
            var stopwatch = Stopwatch.StartNew();
                if (port.BytesToRead < minPacketSize)
                {
                     throw new DataFormatException($"Insufficient packet boundary detected. Expected minimum of {minPacketSize} bytes, but found only {port.BytesToRead}.");
                }

                // Read the required data amount, ensuring we don't exceed available bytes if validation passes partially.
                var buffer = new byte[bytesAmount];
                int totalBytesRead = port.Read(buffer, 0, Math.Min(bytesAmount, port.BytesToRead));
                
                if (totalBytesRead < bytesAmount)
                {
                    // This case should ideally be caught by the initial check, but acts as a safeguard.
                    throw new DataFormatException($"Failed to read expected {bytesAmount} bytes; only read {totalBytesRead} bytes.");
                }
        }            while (port.BytesToRead < bytesAmount)
            {
                if (stopwatch.Elapsed > timeout)
                {
                    throw new TimeoutException("Timeout reached while waiting for data.");
                }

                // Using Thread.Sleep(1) is inherently inefficient, but keeping the logic as per original code structure.
                // The calling code MUST ensure 'port' implements IDisposable and is disposed of using a 'using' statement.
                Thread.Sleep(1);
            }
        }

        /// <summary>
        /// Executes an action on a disposable resource, ensuring the resource is properly cleaned up (disposed) 
        /// regardless of whether the action succeeds or fails. This pattern enforces RAII principles for serial ports.
        /// </summary>
        /// <typeparam name=\"T\">The type of the disposable resource.</typeparam>
        /// <param name=\"resourceInstance">The disposable resource instance (e.g., a wrapper around SerialPort).</param>
        /// <param name=\"action\">The action to perform with the resource.</param>
        public static void ExecuteWithDisposal<T : IDisposable>(T resourceInstance, Action action) where T : class
        {
            try
            {
                // The 'using' block pattern is the C# standard for reliable disposal. 
                // We execute the action, but rely on the calling context to wrap this method call in a 'using' statement 
                // if resourceInstance itself needs disposing outside of the scope provided by the caller.
                action();
            }
            catch (Exception ex)
            {
                // Rethrow any exception that occurred during action execution
                throw;
            }
            finally
            {
                // Ensure disposal happens even if an exception was thrown.
                resourceInstance.Dispose();
            }
        }
    }
}