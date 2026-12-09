using DynamixelCSharp.Channels;
using Microsoft.Extensions.Time.Testing;

namespace DynamixelCSharp.UnitTest.Channels
{
    public class SerialPortExtensionsTests
    {
        [Fact]
        public async Task WaitForDataAsync_DataAvailableImmediately_DoesNotThrow()
        {
            // Arrange
            var timeProvider = new FakeTimeProvider();
            using var port = new FakeSerialPort(() => 5);

            // Act
            var task = port.WaitForDataAsync(5, TimeSpan.FromMilliseconds(50), timeProvider);

            // Assert
            await task;
        }

        [Fact]
        public async Task WaitForDataAsync_NotEnoughData_ThrowsTimeoutExceptionAtExactDeadline()
        {
            // Arrange
            var timeProvider = new FakeTimeProvider();
            using var port = new FakeSerialPort(() => 0);

            // Act
            var task = port.WaitForDataAsync(5, TimeSpan.FromMilliseconds(50), timeProvider);
            timeProvider.Advance(TimeSpan.FromMilliseconds(49));
            var notCompleted = !task.IsCompleted;
            timeProvider.Advance(TimeSpan.FromMilliseconds(2));

            // Assert
            Assert.True(notCompleted, "Task should not complete before the exact deadline.");
            await Assert.ThrowsAsync<TimeoutException>(() => task);
        }

        [Fact]
        public async Task WaitForDataAsync_CancelledBeforeStart_ThrowsOperationCanceledException()
        {
            // Arrange
            var timeProvider = new FakeTimeProvider();
            using var port = new FakeSerialPort(() => 0);
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();

            // Act
            var task = port.WaitForDataAsync(5, TimeSpan.FromMilliseconds(50), timeProvider, cancellation.Token);

            // Assert
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        }

        [Fact]
        public async Task WaitForDataAsync_CancelledDuringWait_ThrowsOperationCanceledException()
        {
            // Arrange
            var timeProvider = new FakeTimeProvider();
            using var port = new FakeSerialPort(() => 0);
            using var cancellation = new CancellationTokenSource();

            // Act
            var task = port.WaitForDataAsync(5, TimeSpan.FromMilliseconds(500), timeProvider, cancellation.Token);
            timeProvider.Advance(TimeSpan.FromMilliseconds(1));
            cancellation.Cancel();

            // Assert
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        }
    }
}
