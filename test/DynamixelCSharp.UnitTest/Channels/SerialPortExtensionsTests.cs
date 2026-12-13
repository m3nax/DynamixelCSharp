using System.Diagnostics;
using DynamixelCSharp.Channels;
using Microsoft.Extensions.Time.Testing;

namespace DynamixelCSharp.UnitTest.Channels
{
    public class SerialPortExtensionsTests
    {
        [Fact]
        public async Task WaitForDataAsync_DataAlreadyAvailable_ReturnsWithoutException()
        {
            // Arrange
            using var port = new FakeSerialPort(() => 5);

            // Act
            var exception = await Record.ExceptionAsync(() => port.WaitForDataAsync(5, TimeSpan.FromSeconds(1), new FakeTimeProvider(), CancellationToken.None));

            // Assert
            Assert.Null(exception);
        }

        [Fact]
        public async Task WaitForDataAsync_Timeout_FiresAtExactTimeout_Deterministic()
        {
            // Arrange
            var timeProvider = new FakeTimeProvider();
            using var port = new FakeSerialPort(() => 0);
            using var signal = new ManualResetEventSlim(false);

            // Act: start the wait on a back-grounded task. The hook fires AFTER the delay
            // is registered, so awaiting the signal guarantees the timer is pending.
            var waitTask = Task.Run(() => port.WaitForDataAsync(5, TimeSpan.FromMilliseconds(50), timeProvider, CancellationToken.None, signal.Set), TestContext.Current.CancellationToken);
            signal.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            // Advance just enough that the timeout has NOT fired yet.
            timeProvider.Advance(TimeSpan.FromMilliseconds(49));
            Assert.False(waitTask.IsCompleted, "Wait should still be pending at 49 ms.");

            // Advance the final 1 ms: the timeout must fire.
            timeProvider.Advance(TimeSpan.FromMilliseconds(1));

            // Assert: TimeoutException surfaces, never OperationCanceledException.
            var exception = await Record.ExceptionAsync(() => waitTask);
            Assert.IsType<TimeoutException>(exception);
        }

        [Fact]
        public async Task WaitForDataAsync_AbsoluteDeadline_NeverExtendsPastEntryTimeout()
        {
            // Arrange: partial data (1 byte), never 5. Wait must re-enter on the event and
            // recompute remaining from the SINGLE entry deadline — not a fresh full timeout.
            var timeProvider = new FakeTimeProvider();
            using var port = new FakeSerialPort(() => 1);
            using var signal = new ManualResetEventSlim(false);

            // Act
            var waitTask = Task.Run(() => port.WaitForDataAsync(5, TimeSpan.FromMilliseconds(50), timeProvider, CancellationToken.None, signal.Set), TestContext.Current.CancellationToken);
            signal.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            // Advance 30 ms of fake time, then raise the event from the test thread.
            timeProvider.Advance(TimeSpan.FromMilliseconds(30));
            port.RaiseDataReceived();

            // Give the re-loop a real-time moment to re-subscribe (bounded, synchronous work).
            Thread.Sleep(20);

            // Advance the remaining 20 ms: fake time now 50 — the entry deadline. Correct
            // implementation fires the timeout here; a fresh-timeout implementation would
            // not fire (it would allow another full 50 ms).
            timeProvider.Advance(TimeSpan.FromMilliseconds(20));

            // Assert: the wait completed with TimeoutException at the original 50 ms deadline.
            var exception = await Record.ExceptionAsync(() => waitTask);
            Assert.IsType<TimeoutException>(exception);
        }

        [Fact]
        public async Task WaitForDataAsync_Cancellation_ThrowsOperationCanceledException_NoPartialResponse()
        {
            // Arrange
            var timeProvider = new FakeTimeProvider();
            using var port = new FakeSerialPort(() => 0);
            using var signal = new ManualResetEventSlim(false);
            using var cts = new CancellationTokenSource();

            // Act
            var waitTask = Task.Run(() => port.WaitForDataAsync(5, TimeSpan.FromSeconds(1), timeProvider, cts.Token, signal.Set), TestContext.Current.CancellationToken);
            signal.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            // Cancel while the delay is pending.
            cts.Cancel();

            // Assert: OCE surfaces (never TimeoutException); no buffer / no success.
            var exception = await Record.ExceptionAsync(() => waitTask);
            Assert.IsType<OperationCanceledException>(exception);
        }

        [Fact]
        public async Task WaitForDataAsync_LostWakeUp_ReCheckAfterSubscribeReturnsPromptly()
        {
            // Arrange: first BytesToRead call returns < bytesAmount (gap). The data then
            // arrives synchronously inside the bytesToRead lambda so that the after-subscribe
            // RE-CHECK sees the bytes. Enqueue the reply and raise the event on the SECOND call.
            var timeProvider = new FakeTimeProvider();
            var calls = 0;
            using var port = new FakeSerialPort();
            port.SetBytesToRead(() =>
            {
                calls++;
                if (calls == 2)
                {
                    port.EnqueueResponse(new byte[5]); // raises DataReceived synchronously
                    return 5;                            // RE-CHECK sees the bytes
                }

                return 0; // quick-check: gap
            });

            // Act
            var exception = await Record.ExceptionAsync(() => port.WaitForDataAsync(5, TimeSpan.FromSeconds(1), timeProvider, CancellationToken.None));

            // Assert: returns promptly with the correct bytes, no timeout. Call count is at
            // least 2, meaning the quick-check and the re-check both ran (gap was exercised).
            Assert.Null(exception);
            Assert.True(calls >= 2, $"Expected at least a quick-check and an after-subscribe re-check; got {calls} call(s).");
        }

        [Fact]
        public async Task WaitForDataAsync_EventArrives_CompletesWithoutAdvance()
        {
            // Arrange: bytes enqueued + DataReceived raised from a test-side task; the wait
            // must complete without any timeProvider.Advance.
            var timeProvider = new FakeTimeProvider();
            using var port = new FakeSerialPort(); // buffered mode; bytes count toward BytesToRead

            // Act
            var waitTask = port.WaitForDataAsync(5, TimeSpan.FromSeconds(10), timeProvider, CancellationToken.None, onWaitStarted: null);

            var testSide = Task.Run(
                async () =>
                {
                    await Task.Delay(50).ConfigureAwait(true); // let the wait subscribe
                    port.EnqueueResponse(new byte[5]); // enqueues + raises DataReceived synchronously
                },
                TestContext.Current.CancellationToken);

            var exception = await Record.ExceptionAsync(() => waitTask);
            await testSide.ConfigureAwait(true);

            // Assert: completes without any Advance (the fake clock was never advanced here).
            Assert.Null(exception);
        }

        [Fact]
        public async Task WaitForDataAsync_PreCancelledToken_ThrowsBeforeWriting()
        {
            // Arrange
            var timeProvider = new FakeTimeProvider();
            using var port = new FakeSerialPort(() => 5);

            // Act
            var exception = await Record.ExceptionAsync(() => port.WaitForDataAsync(5, TimeSpan.FromSeconds(1), timeProvider, new CancellationToken(true)));

            // Assert
            Assert.IsType<OperationCanceledException>(exception);
            Assert.True(exception is OperationCanceledException);
        }

        [Fact]
        public void WaitForData_EventArrivesAfterSubscribe_CompletesPromptly()
        {
            // Arrange: buffered mode; the response is enqueued from a test-side task after the
            // wait has subscribed, so the event is what unblocks it (not the quick-check).
            using var port = new FakeSerialPort();
            using var waited = new ManualResetEventSlim(false);
            var stopwatch = Stopwatch.StartNew();

            var waitTask = Task.Run(
                () =>
                {
                    port.WaitForData(5, TimeSpan.FromSeconds(1));
                    waited.Set();
                },
                TestContext.Current.CancellationToken);

            // Give the wait time to subscribe, then raise from a test-side thread.
            Thread.Sleep(20);
            port.EnqueueResponse(new byte[5]);

            // Assert: completes well under the 1 s timeout.
            Assert.True(waited.Wait(TimeSpan.FromSeconds(2)), "Wait did not complete.");
            Assert.True(stopwatch.ElapsedMilliseconds < 500, $"Elapsed {stopwatch.ElapsedMilliseconds} ms — expected well under the timeout.");
        }

        [Fact]
        public void WaitForData_Timeout_FiresAtDeadlineWithTightBound()
        {
            // Arrange
            using var port = new FakeSerialPort(() => 0);
            var timeout = TimeSpan.FromMilliseconds(50);
            var stopwatch = Stopwatch.StartNew();

            // Act
            var action = () => port.WaitForData(5, timeout);

            // Assert: tight bound around the timeout (real-time Stopwatch path, not the loose 45–500 ms).
            Assert.Throws<TimeoutException>(action);
            Assert.InRange(stopwatch.ElapsedMilliseconds, 45, 100);
        }

        [Fact]
        public void WaitForData_SubscriptionReleasedAfterTimeout_LateRaiseDoesNotWakeNextWait()
        {
            // Arrange: first wait times out; a late raise must not wake the next wait.
            using var port = new FakeSerialPort(() => 0);
            var timeout = TimeSpan.FromMilliseconds(50);

            // Act
            Assert.Throws<TimeoutException>(() => port.WaitForData(5, timeout));

            // Late raise: must NOT wake the next wait (subscription was released in finally).
            port.RaiseDataReceived();

            // Next wait must time out per its own timeout (not return early).
            var stopwatch = Stopwatch.StartNew();
            Assert.Throws<TimeoutException>(() => port.WaitForData(5, timeout));
            Assert.InRange(stopwatch.ElapsedMilliseconds, 45, 150);
        }

        [Fact]
        public void WaitForData_DataAlreadyAvailable_ReturnsWithoutException()
        {
            // Arrange
            using var port = new FakeSerialPort(() => 5);

            // Act
            var exception = Record.Exception(() => port.WaitForData(5, TimeSpan.FromMilliseconds(500)));

            // Assert
            Assert.Null(exception);
        }
    }
}
