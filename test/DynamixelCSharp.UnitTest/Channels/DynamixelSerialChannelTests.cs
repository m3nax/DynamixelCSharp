using System.Diagnostics;
using DynamixelCSharp.Channels;
using Microsoft.Extensions.Time.Testing;

namespace DynamixelCSharp.UnitTest.Channels
{
    public class DynamixelSerialChannelTests
    {
        public static TheoryData<TimeSpan> NonPositiveTimeouts() => new()
        {
            TimeSpan.Zero,
            TimeSpan.FromMilliseconds(-1),
        };

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(int.MinValue)]
        public void Constructor_InvalidBaudRate_ThrowsArgumentOutOfRangeException(int baudRate)
        {
            // Arrange

            // Act
            var ex = Assert.Throws<ArgumentOutOfRangeException>(() => new DynamixelSerialChannel("COM3", baudRate));

            // Assert
            Assert.Equal("baudRate", ex.ParamName);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        [InlineData(int.MinValue)]
        public void Constructor_InvalidBaudRateWithReadTimeout_ThrowsArgumentOutOfRangeException(int baudRate)
        {
            // Arrange

            // Act
            var ex = Assert.Throws<ArgumentOutOfRangeException>(() => new DynamixelSerialChannel("COM3", baudRate, TimeSpan.FromMilliseconds(50)));

            // Assert
            Assert.Equal("baudRate", ex.ParamName);
        }

        [Fact]
        public void Constructor_ValidBaudRate_SetsProperties()
        {
            // Arrange

            // Act
            using var channel = new DynamixelSerialChannel("COM3", 57600);

            // Assert
            Assert.Equal("COM3", channel.PortName);
            Assert.Equal(57600, channel.BaudRate);
            Assert.Equal(TimeSpan.FromMilliseconds(50), channel.ReadTimeout);
        }

        [Fact]
        public void Constructor_CustomTimeout_IsStored()
        {
            // Arrange
            var timeout = TimeSpan.FromMilliseconds(200);

            // Act
            using var channel = new DynamixelSerialChannel("COM1", 1000000, timeout);

            // Assert
            Assert.Equal(timeout, channel.ReadTimeout);
        }

        [Theory]
        [MemberData(nameof(NonPositiveTimeouts))]
        public void Constructor_NonPositiveTimeout_ThrowsArgumentOutOfRangeException(TimeSpan timeout)
        {
            // Arrange

            // Act
            var ctor = () => new DynamixelSerialChannel("COM1", 1000000, timeout);

            // Assert
            var exception = Assert.Throws<ArgumentOutOfRangeException>(ctor);
            Assert.Equal("readTimeout", exception.ParamName);
        }

        [Fact]
        public void Send_ResponseArrivesWithinReadTimeout_ReturnsResponse()
        {
            // Arrange
            // Buffered mode: the reply is enqueued synchronously inside Write (OnWrite), before
            // WaitForData subscribes — so this test proves the quick-check-at-entry path, NOT the
            // event-unblock path (the event path is proven by the deterministic async tests).
            byte[] command = [0xFF, 0xFF, 0x01, 0x02, 0x01, 0xFB];
            byte[] response = [0xFF, 0xFF, 0x01, 0x02, 0x00, 0xFC];
            using var port = new FakeSerialPort();
            port.OnWrite = _ => port.EnqueueResponse(response);
            using var channel = new DynamixelSerialChannel("COM1", 1000000, TimeSpan.FromSeconds(1), port);

            // Act
            var result = channel.Send(command, response.Length);

            // Assert
            Assert.Equal(command, port.Written);
            Assert.Equal(response, result);
        }

        [Fact]
        public void Send_NoResponse_ThrowsTimeoutExceptionAfterReadTimeout()
        {
            // Arrange — smoke test (real-time wait); not a tight-timeout assertion.
            using var port = new FakeSerialPort(() => 0);
            using var channel = new DynamixelSerialChannel("COM1", 1000000, TimeSpan.FromMilliseconds(50), port);
            var stopwatch = Stopwatch.StartNew();

            // Act
            var send = () => channel.Send([0xFF, 0xFF, 0x01, 0x02, 0x01, 0xFB], 6);

            // Assert
            Assert.Throws<TimeoutException>(send);
            Assert.InRange(stopwatch.ElapsedMilliseconds, 45, 500);
        }

        [Fact]
        public void Send_AfterTimeout_LateReplyIsDiscarded_ReturnsOwnResponse()
        {
            // Arrange
            byte[] command1 = [0xFF, 0xFF, 0x01, 0x04, 0x02, 0x2B, 0x01, 0xCC]; // read temperature
            byte[] reply1 = [0xFF, 0xFF, 0x01, 0x03, 0x00, 0x20, 0xDB];
            byte[] command2 = [0xFF, 0xFF, 0x01, 0x04, 0x02, 0x24, 0x02, 0xD2]; // read position
            byte[] reply2 = [0xFF, 0xFF, 0x01, 0x04, 0x00, 0x00, 0x02, 0xF8];
            using var port = new FakeSerialPort();
            using var channel = new DynamixelSerialChannel("COM1", 1000000, TimeSpan.FromMilliseconds(50), port);
            Assert.Throws<TimeoutException>(() => channel.Send(command1, reply1.Length));
            port.EnqueueResponse(reply1);                      // late reply to command1 lands in the buffer
            port.OnWrite = _ => port.EnqueueResponse(reply2);  // servo answers command2

            // Act
            var result = channel.Send(command2, reply2.Length);

            // Assert
            Assert.Equal(command2, port.Written);
            Assert.Equal(reply2, result);
            Assert.Equal(0, port.BytesToRead);
        }

        [Fact]
        public void Send_PartialStaleBytesInBuffer_ReturnsOwnResponse()
        {
            // Arrange
            byte[] command2 = [0xFF, 0xFF, 0x01, 0x04, 0x02, 0x24, 0x02, 0xD2]; // read position
            byte[] reply2 = [0xFF, 0xFF, 0x01, 0x04, 0x00, 0x00, 0x02, 0xF8];
            using var port = new FakeSerialPort();
            using var channel = new DynamixelSerialChannel("COM1", 1000000, TimeSpan.FromMilliseconds(50), port);
            port.EnqueueResponse([0xFF, 0xFF, 0x01]);          // partial stale packet left in the buffer
            port.OnWrite = _ => port.EnqueueResponse(reply2);  // servo answers command2

            // Act
            var result = channel.Send(command2, reply2.Length);

            // Assert
            Assert.Equal(reply2, result);
        }

        [Fact]
        public void Send_DiscardsInputBufferBeforeWrite()
        {
            // Arrange
            byte[] reply = [0xFF, 0xFF, 0x01, 0x02, 0x00, 0xFC];
            using var port = new FakeSerialPort();
            using var channel = new DynamixelSerialChannel("COM1", 1000000, TimeSpan.FromMilliseconds(50), port);
            port.OnWrite = _ => port.EnqueueResponse(reply);

            // Act
            channel.Send([0xFF, 0xFF, 0x01, 0x02, 0x01, 0xFB], 6);

            // Assert
            Assert.Equal(1, port.DiscardInBufferCalls);
        }

        [Fact]
        public async Task SendAsyncCore_Timeout_FiresAtExactReadTimeout_Deterministic()
        {
            // Arrange
            var timeProvider = new FakeTimeProvider();
            using var port = new FakeSerialPort(() => 0); // never any data
            using var channel = new DynamixelSerialChannel("COM1", 1000000, TimeSpan.FromMilliseconds(50), port, timeProvider);
            using var signal = new ManualResetEventSlim(false);

            // Act: start the send on a back-grounded task. The hook fires AFTER the delay is
            // registered, so awaiting the signal guarantees the timer is pending.
            var sendTask = Task.Run(() => channel.SendAsyncCore([0xFF, 0xFF, 0x01], 6, CancellationToken.None, signal.Set));
            signal.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            // Advance just enough that the timeout has NOT fired yet.
            timeProvider.Advance(TimeSpan.FromMilliseconds(49));
            Assert.False(sendTask.IsCompleted, "Send should still be pending at 49 ms.");

            // Advance the final 1 ms: the timeout must fire.
            timeProvider.Advance(TimeSpan.FromMilliseconds(1));

            // Assert: TimeoutException surfaces, never OperationCanceledException.
            var exception = await Record.ExceptionAsync(() => sendTask);
            Assert.IsType<TimeoutException>(exception);
        }

        [Fact]
        public async Task SendAsyncCore_Cancellation_ThrowsOperationCanceledException_NoPartialResponse()
        {
            // Arrange
            var timeProvider = new FakeTimeProvider();
            using var port = new FakeSerialPort(() => 0);
            using var channel = new DynamixelSerialChannel("COM1", 1000000, TimeSpan.FromSeconds(1), port, timeProvider);
            using var signal = new ManualResetEventSlim(false);
            using var cts = new CancellationTokenSource();

            // Act
            var sendTask = Task.Run(() => channel.SendAsyncCore([0xFF, 0xFF, 0x01], 6, cts.Token, signal.Set));
            signal.Wait(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

            // Cancel at ~10 ms of fake time while the delay is pending.
            timeProvider.Advance(TimeSpan.FromMilliseconds(10));
            cts.Cancel();

            // Assert: OCE surfaces (never TimeoutException); no response buffer was returned.
            var exception = await Record.ExceptionAsync(() => sendTask);
            Assert.IsType<OperationCanceledException>(exception);
        }

        [Fact]
        public async Task SendAsyncCore_EventArrives_CompletesWithoutAdvance_ReturnsCorrectResponse()
        {
            // Arrange: buffered fake; the reply is enqueued from a test-side task after a real
            // delay, so the DataReceived event is what unblocks the wait — no Advance needed.
            var timeProvider = new FakeTimeProvider();
            using var port = new FakeSerialPort();
            using var channel = new DynamixelSerialChannel("COM1", 1000000, TimeSpan.FromSeconds(10), port, timeProvider);
            byte[] reply = [0xFF, 0xFF, 0x01, 0x02, 0x00, 0xFC];

            // Act
            var sendTask = channel.SendAsyncCore([0xFF, 0xFF, 0x01, 0x02, 0x01, 0xFB], reply.Length, CancellationToken.None, onWaitStarted: null);

            var testSide = Task.Run(
                async () =>
                {
                    await Task.Delay(50).ConfigureAwait(true); // let the send subscribe to the wait
                    port.EnqueueResponse(reply);
                },
                TestContext.Current.CancellationToken);

            var result = await sendTask.ConfigureAwait(true);
            await testSide.ConfigureAwait(true);

            // Assert: completes without any timeProvider.Advance and returns the correct reply.
            Assert.Equal(reply, result);
        }

        [Fact]
        public async Task SendAsyncCore_PreCancelledToken_ThrowsBeforeAnyIo_NoBuffer()
        {
            // Arrange
            var timeProvider = new FakeTimeProvider();
            using var port = new FakeSerialPort();
            using var channel = new DynamixelSerialChannel("COM1", 1000000, TimeSpan.FromMilliseconds(50), port, timeProvider);

            // Act
            var exception = await Record.ExceptionAsync(() => channel.SendAsyncCore([0xFF, 0xFF, 0x01], 6, new CancellationToken(true), onWaitStarted: null));

            // Assert: OCE before any I/O; no buffer returned.
            Assert.IsType<OperationCanceledException>(exception);
            Assert.Equal(0, port.OpenCalls);
            Assert.Equal(0, port.DiscardInBufferCalls);
            Assert.Empty(port.Written);
        }

        [Fact]
        public async Task SendAsyncCore_SemaphoreSerializesConcurrentCalls_MaxInFlightNeverExceedsOne()
        {
            // Arrange: buffered fake; the reply is enqueued inside Write so the wait returns at
            // the quick-check. Two concurrent sends must never be in-flight at the same time.
            var timeProvider = new FakeTimeProvider();
            using var port = new FakeSerialPort();
            using var channel = new DynamixelSerialChannel("COM1", 1000000, TimeSpan.FromMilliseconds(50), port, timeProvider);
            byte[] reply = [0xFF, 0xFF, 0x01, 0x04, 0x00, 0x00, 0x02, 0xF8];
            port.OnWrite = _ => port.EnqueueResponse(reply);

            // Act
            var first = channel.SendAsyncCore([0xFF, 0xFF, 0x01, 0x04, 0x02, 0x02, 0x01, 0x00], reply.Length, CancellationToken.None, onWaitStarted: null);
            var second = channel.SendAsyncCore([0xFF, 0xFF, 0x01, 0x04, 0x02, 0x02, 0x01, 0x00], reply.Length, CancellationToken.None, onWaitStarted: null);
            var results = await Task.WhenAll(first, second);

            // Assert: I/O was serialized through the semaphore (max observed in-flight == 1) and
            // both calls completed with the correct response.
            Assert.Equal(1, port.MaxInFlight);
            Assert.All(results, r => Assert.Equal(reply, r));
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(int.MinValue)]
        public void Send_ResponseLengthTooSmall_ThrowsArgumentOutOfRangeException_BeforeIo(int responseLength)
        {
            // Arrange
            using var port = new FakeSerialPort();
            using var channel = new DynamixelSerialChannel("COM1", 1000000, TimeSpan.FromMilliseconds(50), port);

            // Act
            var exception = Assert.Throws<ArgumentOutOfRangeException>(() => channel.Send([0xFF, 0xFF, 0x01], responseLength));

            // Assert: no I/O performed.
            Assert.Equal("responseLength", exception.ParamName);
            Assert.Equal(0, port.DiscardInBufferCalls);
            Assert.Empty(port.Written);
        }

        [Fact]
        public void Send_ResponseLengthAboveMax_ThrowsArgumentOutOfRangeException_BeforeAllocation()
        {
            // Arrange
            using var port = new FakeSerialPort();
            using var channel = new DynamixelSerialChannel("COM1", 1000000, TimeSpan.FromMilliseconds(50), port);

            // Act
            var exception = Assert.Throws<ArgumentOutOfRangeException>(() => channel.Send([0xFF, 0xFF, 0x01], DynamixelSerialChannel.MaxResponseLength + 1));

            // Assert: no I/O performed.
            Assert.Equal("responseLength", exception.ParamName);
            Assert.Equal(0, port.DiscardInBufferCalls);
            Assert.Empty(port.Written);
        }

        [Fact]
        public void Send_MaxResponseLength_PassesValidation()
        {
            // Arrange
            byte[] reply = new byte[DynamixelSerialChannel.MaxResponseLength];
            using var port = new FakeSerialPort();
            port.OnWrite = _ => port.EnqueueResponse(reply);
            using var channel = new DynamixelSerialChannel("COM1", 1000000, TimeSpan.FromSeconds(1), port);

            // Act
            var result = channel.Send([0xFF, 0xFF, 0x01], DynamixelSerialChannel.MaxResponseLength);

            // Assert: validation passes; the buffer is allocated and read.
            Assert.Equal(reply, result);
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(int.MinValue)]
        public async Task SendAsyncCore_ResponseLengthTooSmall_ThrowsArgumentOutOfRangeException_BeforeIo(int responseLength)
        {
            // Arrange
            var timeProvider = new FakeTimeProvider();
            using var port = new FakeSerialPort();
            using var channel = new DynamixelSerialChannel("COM1", 1000000, TimeSpan.FromMilliseconds(50), port, timeProvider);

            // Act
            var exception = await Record.ExceptionAsync(() => channel.SendAsyncCore([0xFF, 0xFF, 0x01], responseLength, CancellationToken.None, onWaitStarted: null));

            // Assert: no I/O performed.
            Assert.IsType<ArgumentOutOfRangeException>(exception);
            Assert.Equal(0, port.DiscardInBufferCalls);
            Assert.Empty(port.Written);
        }

        [Fact]
        public async Task SendAsyncCore_ResponseLengthAboveMax_ThrowsArgumentOutOfRangeException_BeforeAllocation()
        {
            // Arrange
            var timeProvider = new FakeTimeProvider();
            using var port = new FakeSerialPort();
            using var channel = new DynamixelSerialChannel("COM1", 1000000, TimeSpan.FromMilliseconds(50), port, timeProvider);

            // Act
            var exception = await Record.ExceptionAsync(() => channel.SendAsyncCore([0xFF, 0xFF, 0x01], DynamixelSerialChannel.MaxResponseLength + 1, CancellationToken.None, onWaitStarted: null));

            // Assert: no I/O performed.
            Assert.IsType<ArgumentOutOfRangeException>(exception);
            Assert.Equal(0, port.DiscardInBufferCalls);
            Assert.Empty(port.Written);
        }

        [Fact]
        public async Task SendAsyncCore_MaxResponseLength_PassesValidation()
        {
            // Arrange
            var timeProvider = new FakeTimeProvider();
            byte[] reply = new byte[DynamixelSerialChannel.MaxResponseLength];
            using var port = new FakeSerialPort();
            port.OnWrite = _ => port.EnqueueResponse(reply);
            using var channel = new DynamixelSerialChannel("COM1", 1000000, TimeSpan.FromSeconds(1), port, timeProvider);

            // Act
            var result = await channel.SendAsyncCore([0xFF, 0xFF, 0x01], DynamixelSerialChannel.MaxResponseLength, CancellationToken.None, onWaitStarted: null);

            // Assert: validation passes; the buffer is allocated and read.
            Assert.Equal(reply, result);
        }

        [Fact]
        public async Task SendAsyncCore_Smoke_RealDelayThenEnqueueAndRaise_ReturnsCorrectResponse()
        {
            // Arrange — smoke test, not a benchmark: no tight timing assertion.
            // Byte setup: the delayed task enqueues the reply AND raises DataReceived at the same
            // moment (EnqueueResponse raises synchronously; the explicit raise is harmless).
            var timeProvider = new FakeTimeProvider();
            using var port = new FakeSerialPort();
            using var channel = new DynamixelSerialChannel("COM1", 1000000, TimeSpan.FromSeconds(10), port, timeProvider);
            byte[] reply = [0xFF, 0xFF, 0x01, 0x02, 0x00, 0xFC];

            // Act
            var sendTask = channel.SendAsyncCore([0xFF, 0xFF, 0x01, 0x02, 0x01, 0xFB], reply.Length, CancellationToken.None, onWaitStarted: null);

            var testSide = Task.Run(
                async () =>
                {
                    await Task.Delay(5).ConfigureAwait(true); // real ~5 ms delay to let the send subscribe to the wait
                    port.EnqueueResponse(reply); // enqueue + raise synchronously
                    port.RaiseDataReceived();    // explicit raise (harmless; nothing else subscribes)
                },
                TestContext.Current.CancellationToken);

            var result = await sendTask.ConfigureAwait(true);
            await testSide.ConfigureAwait(true);

            // Assert: non-null response equals the reply, no exception. No elapsed<500 ms
            // timing assertion — this is smoke, not a benchmark.
            Assert.NotNull(result);
            Assert.Equal(reply, result);
        }
    }
}
