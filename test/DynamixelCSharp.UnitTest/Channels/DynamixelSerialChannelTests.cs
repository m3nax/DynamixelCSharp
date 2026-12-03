using System.Diagnostics;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace DynamixelCSharp.UnitTest.Channels
{
    using DynamixelCSharp.Channels;

    public class DynamixelSerialChannelTests
    {
        private static readonly TimeSpan DefaultTimeout = TimeSpan.FromMilliseconds(50);

        private const int GuardSeconds = 10;

        public static TheoryData<TimeSpan> NonPositiveTimeouts() => new()
        {
            TimeSpan.Zero,
            TimeSpan.FromMilliseconds(-1),
        };

        [Fact]
        public void Constructor_NullPortName_ThrowsArgumentException() =>
            Assert.Throws<ArgumentException>(() => new DynamixelSerialChannel(null!, 57600));

        [Theory]
        [InlineData("")]
        [InlineData("   ")]
        public void Constructor_WhitespacePortName_ThrowsArgumentException(string portName) =>
            Assert.Throws<ArgumentException>(() => new DynamixelSerialChannel(portName, 57600));

        [Theory]
        [InlineData(0)]
        [InlineData(-1)]
        public void Constructor_NonPositiveBaudRate_ThrowsArgumentOutOfRangeException(int baudRate) =>
            Assert.Throws<ArgumentOutOfRangeException>(() => new DynamixelSerialChannel("COM1", baudRate));

        [Theory]
        [MemberData(nameof(NonPositiveTimeouts))]
        public void Constructor_NonPositiveReadTimeout_ThrowsArgumentOutOfRangeException(TimeSpan readTimeout) =>
            Assert.Throws<ArgumentOutOfRangeException>(() => new DynamixelSerialChannel("COM1", 57600, readTimeout));

        [Fact]
        public void Constructor_ValidArguments_KeepsPublicProperties()
        {
            var readTimeout = TimeSpan.FromMilliseconds(50);
            using var channel = new DynamixelSerialChannel("COM1", 57600, readTimeout);

            Assert.Equal("COM1", channel.PortName);
            Assert.Equal(57600, channel.BaudRate);
            Assert.Equal(readTimeout, channel.ReadTimeout);
            Assert.Equal(DynamixelChannelStatus.Closed, channel.Status);
        }

        [Fact]
        public void Send_DiscardsBeforeWrite()
        {
            var fake = new FakeSerialPort();
            var channel = new DynamixelSerialChannel("COM1", 57600, DefaultTimeout, fake, new FakeTimeProvider());

            channel.Send([1, 2], 0);

            Assert.Equal(1, fake.DiscardInBufferCalls);
            Assert.Equal(new byte[] { 1, 2 }, fake.Written);
        }

        [Fact]
        public void Send_EmptyResponse_DiscardsAndWrites_ReturnsEmpty()
        {
            var fake = new FakeSerialPort();
            var channel = new DynamixelSerialChannel("COM1", 57600, DefaultTimeout, fake, new FakeTimeProvider());

            var response = channel.Send([1, 2], 0);

            Assert.Empty(response);
            Assert.Equal(1, fake.DiscardInBufferCalls);
            Assert.Equal(new byte[] { 1, 2 }, fake.Written);
        }

        [Fact]
        public async Task SendAsync_FullRead_ReturnsBytes_AndCompletesSynchronously()
        {
            // FAKE-PATH guarantee only: buffered mode + FakeTimeProvider; a full-read buffered reply
            // completes synchronously (fake elapsed == TimeSpan.Zero).
            var fake = new FakeSerialPort();
            fake.OnWrite = _ => fake.EnqueueResponse([0xAA, 0xBB, 0xCC]);
            var fakeTime = new FakeTimeProvider();
            var channel = new DynamixelSerialChannel("COM1", 57600, DefaultTimeout, fake, fakeTime);

            var t0 = fakeTime.GetTimestamp();
            var task = channel.SendAsync([0x01], 3);
            var response = await task.WaitAsync(TimeSpan.FromSeconds(GuardSeconds));

            Assert.Equal(new byte[] { 0xAA, 0xBB, 0xCC }, response);
            Assert.Equal(TimeSpan.Zero, fakeTime.GetElapsedTime(t0));
        }

        [Fact]
        public async Task SendAsync_ShortRead_ReassemblesAcrossChunks_AndCountsReads()
        {
            var fake = new FakeSerialPort();
            fake.MaxChunkBytes = 2; // first Read returns 2 bytes, second returns the remainder
            fake.OnWrite = _ => fake.EnqueueResponse([0x11, 0x22, 0x33, 0x44, 0x55]);
            var fakeTime = new FakeTimeProvider();
            var channel = new DynamixelSerialChannel("COM1", 57600, DefaultTimeout, fake, fakeTime);

            var response = await channel.SendAsync([0x01], 5).WaitAsync(TimeSpan.FromSeconds(GuardSeconds));

            Assert.Equal(new byte[] { 0x11, 0x22, 0x33, 0x44, 0x55 }, response);
            Assert.Equal(3, fake.ReadCalls); // 2-byte chunk + 2-byte chunk + 1-byte chunk
        }

        [Fact]
        public async Task SendAsync_TimeoutPath_CaptureAdvanceAwait_ThrowsTimeoutException_FakePathExactBoundary()
        {
            // FAKE-PATH guarantee only: scripted 0-read mode; async test carries a timeout guard.
            var fake = new FakeSerialPort();
            var fakeTime = new FakeTimeProvider();
            var channel = new DynamixelSerialChannel("COM1", 57600, DefaultTimeout, fake, fakeTime);

            var t0 = fakeTime.GetTimestamp();
            var task = channel.SendAsync([0x01], 5);

            fakeTime.Advance(DefaultTimeout);

            var exception = await Assert.ThrowsAsync<TimeoutException>(() => task.WaitAsync(TimeSpan.FromSeconds(GuardSeconds)));
            Assert.Equal("Timeout reached while waiting for data.", exception.Message);
            // Fake-path guarantee: the fake clock moved exactly ReadTimeout since the pinned start.
            Assert.Equal(DefaultTimeout, fakeTime.GetElapsedTime(t0));
        }

        [Fact]
        public async Task SendAsync_ProbeHangGuard_FaultsWithTimeoutException_NotHang()
        {
            // Hang-guard (NOT a validation of the thread-continuation assumption).
            var fake = new FakeSerialPort();
            var fakeTime = new FakeTimeProvider();
            var channel = new DynamixelSerialChannel("COM1", 57600, DefaultTimeout, fake, fakeTime);

            var task = channel.SendAsync([0x01], 3);
            fakeTime.Advance(DefaultTimeout);

            var exception = await Assert.ThrowsAsync<TimeoutException>(() => task.WaitAsync(TimeSpan.FromSeconds(GuardSeconds)));
            Assert.NotNull(exception);
        }

        [Fact]
        public async Task SendAsync_LargeReadTimeout_Succeeds()
        {
            var fake = new FakeSerialPort();
            fake.OnWrite = _ => fake.EnqueueResponse([0x01, 0x02, 0x03]);
            var fakeTime = new FakeTimeProvider();
            var channel = new DynamixelSerialChannel("COM1", 57600, TimeSpan.FromSeconds(5), fake, fakeTime);

            var response = await channel.SendAsync([0x01], 3).WaitAsync(TimeSpan.FromSeconds(GuardSeconds));

            Assert.Equal(new byte[] { 0x01, 0x02, 0x03 }, response);
        }

        [Fact]
        public async Task SendAsync_NullCommand_ThrowsArgumentNullException_NoPortInteraction()
        {
            var fake = new FakeSerialPort();
            var channel = new DynamixelSerialChannel("COM1", 57600, DefaultTimeout, fake, new FakeTimeProvider());

            await Assert.ThrowsAsync<ArgumentNullException>(() => channel.SendAsync(null!, 3).WaitAsync(TimeSpan.FromSeconds(GuardSeconds)));

            Assert.Equal(0, fake.DiscardInBufferCalls);
            Assert.Equal(DynamixelChannelStatus.Closed, channel.Status);
        }

        [Fact]
        public async Task SendAsync_NegativeResponseLength_ThrowsArgumentOutOfRange_NoPortInteraction()
        {
            var fake = new FakeSerialPort();
            var channel = new DynamixelSerialChannel("COM1", 57600, DefaultTimeout, fake, new FakeTimeProvider());

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => channel.SendAsync([0x01], -1).WaitAsync(TimeSpan.FromSeconds(GuardSeconds)));

            Assert.Equal(0, fake.DiscardInBufferCalls);
            Assert.Equal(DynamixelChannelStatus.Closed, channel.Status);
        }

        [Fact]
        public async Task SendAsync_OverMaxResponseLength_ThrowsArgumentOutOfRange()
        {
            var fake = new FakeSerialPort();
            var channel = new DynamixelSerialChannel("COM1", 57600, DefaultTimeout, fake, new FakeTimeProvider());

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => channel.SendAsync([0x01], 1025).WaitAsync(TimeSpan.FromSeconds(GuardSeconds)));
        }

        [Fact]
        public async Task SendAsync_MaxResponseLength_Accepted()
        {
            var fake = new FakeSerialPort();
            fake.OnWrite = _ => fake.EnqueueResponse(new byte[1024]);
            var fakeTime = new FakeTimeProvider();
            var channel = new DynamixelSerialChannel("COM1", 57600, DefaultTimeout, fake, fakeTime);

            var response = await channel.SendAsync([0x01], 1024).WaitAsync(TimeSpan.FromSeconds(GuardSeconds));

            Assert.Equal(1024, response.Length);
        }

        [Fact]
        public async Task SendAsync_IntMaxValue_Rejected()
        {
            var fake = new FakeSerialPort();
            var channel = new DynamixelSerialChannel("COM1", 57600, DefaultTimeout, fake, new FakeTimeProvider());

            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => channel.SendAsync([0x01], int.MaxValue).WaitAsync(TimeSpan.FromSeconds(GuardSeconds)));
        }

        [Fact]
        public async Task SendAsync_PreCanceledToken_ThrowsOperationCanceledException_NoPortInteraction()
        {
            var fake = new FakeSerialPort();
            var channel = new DynamixelSerialChannel("COM1", 57600, DefaultTimeout, fake, new FakeTimeProvider());

            using var cts = new CancellationTokenSource();
            cts.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => channel.SendAsync([0x01], 3, cts.Token).WaitAsync(TimeSpan.FromSeconds(GuardSeconds)));

            Assert.Equal(0, fake.DiscardInBufferCalls);
            Assert.Equal(DynamixelChannelStatus.Closed, channel.Status);
        }

        [Fact]
        public async Task SendAsync_MidWaitCancellation_Cancels_NoAdvance()
        {
            // Capture-cancel-await: cancel while suspended at the Delay, NO fake-time advance.
            var fake = new FakeSerialPort();
            var fakeTime = new FakeTimeProvider();
            var channel = new DynamixelSerialChannel("COM1", 57600, DefaultTimeout, fake, fakeTime);

            using var cts = new CancellationTokenSource();
            var task = channel.SendAsync([0x01], 3, cts.Token);

            // Wait until the first send is inside the critical section (suspended at the Delay).
            var poll = Stopwatch.StartNew();
            while (channel.ConcurrencyDepth == 0 && poll.Elapsed < TimeSpan.FromSeconds(GuardSeconds))
            {
                await Task.Delay(1);
            }

            cts.Cancel();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task.WaitAsync(TimeSpan.FromSeconds(GuardSeconds)));
        }

        [Fact]
        public async Task SendAsync_ChannelUsableAfterTimeout_Succeeds()
        {
            var fake = new FakeSerialPort();
            var fakeTime = new FakeTimeProvider();
            var channel = new DynamixelSerialChannel("COM1", 57600, DefaultTimeout, fake, fakeTime);

            // First send: nothing enqueued (0-read) -> TimeoutException.
            var task1 = channel.SendAsync([0x01], 3);
            fakeTime.Advance(DefaultTimeout);
            await Assert.ThrowsAsync<TimeoutException>(() => task1.WaitAsync(TimeSpan.FromSeconds(GuardSeconds)));

            // Second send: buffered reply now enqueued.
            fake.OnWrite = _ => fake.EnqueueResponse([0x01, 0x02, 0x03]);
            var response = await channel.SendAsync([0x01], 3).WaitAsync(TimeSpan.FromSeconds(GuardSeconds));

            Assert.Equal(new byte[] { 0x01, 0x02, 0x03 }, response);
        }

        [Fact]
        public async Task SendAsync_OpenOnClosedChannel_StatusTransitionsOpenClosedOpen()
        {
            var fake = new FakeSerialPort();
            fake.OnWrite = _ => fake.EnqueueResponse([0x01, 0x02]);
            var fakeTime = new FakeTimeProvider();
            var channel = new DynamixelSerialChannel("COM1", 57600, DefaultTimeout, fake, fakeTime);

            var response = await channel.SendAsync([0x01], 2).WaitAsync(TimeSpan.FromSeconds(GuardSeconds));

            Assert.Equal(DynamixelChannelStatus.Open, channel.Status);
            Assert.Equal(new byte[] { 0x01, 0x02 }, response);

            channel.Close();
            Assert.Equal(DynamixelChannelStatus.Closed, channel.Status);

            channel.Open();
            Assert.Equal(DynamixelChannelStatus.Open, channel.Status);
        }

        [Fact]
        public void Send_SuccessPath_CompletesSynchronously_BufferedMode()
        {
            var fake = new FakeSerialPort();
            fake.OnWrite = _ => fake.EnqueueResponse([0x01, 0x02]);
            var fakeTime = new FakeTimeProvider();
            var channel = new DynamixelSerialChannel("COM1", 57600, DefaultTimeout, fake, fakeTime);

            var t0 = fakeTime.GetTimestamp();
            var response = channel.Send([0x01], 2);

            Assert.Equal(new byte[] { 0x01, 0x02 }, response);
            Assert.Equal(TimeSpan.Zero, fakeTime.GetElapsedTime(t0));
        }

        [Fact]
        public void Send_RealTimeTimeout_ThrowsTimeoutException_Unwrapped()
        {
            // REAL-TIME sync-Send timeout test (NOT FakeTimeProvider-driven, NOT a fake-path guarantee).
            // Internal ctor + FakeSerialPort 0-read + TimeProvider.System injected via the internal seam + small ReadTimeout.
            var fake = new FakeSerialPort(); // 0-read: nothing enqueued
            var channel = new DynamixelSerialChannel("COM1", 57600, TimeSpan.FromMilliseconds(50), fake, TimeProvider.System);

            var stopwatch = Stopwatch.StartNew();

            var exception = Assert.Throws<TimeoutException>(() => channel.Send([0x01], 5));

            stopwatch.Stop();

            Assert.Equal("Timeout reached while waiting for data.", exception.Message);
            // Bounded wall-clock window: small ReadTimeout (50 ms) + scheduler overhead, comfortably below 5 s.
            Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(5), $"Sync Send took {stopwatch.Elapsed}; expected < 5 s.");
        }

        [Fact]
        public async Task SendAsync_Concurrency_MaxObservedNeverExceedsOne()
        {
            // Genuine interleaving: first send (scripted 0-read) is started with Task.Run before the second
            // send; the first suspends at the Delay while holding the semaphore (proven by a latch), the second
            // then blocks on WaitAsync. Max-observed is asserted <= 1; both sends complete (one with
            // TimeoutException as designed, one returning its expected response).
            var fake = new FakeSerialPort();
            var fakeTime = new FakeTimeProvider();
            var channel = new DynamixelSerialChannel("COM1", 57600, DefaultTimeout, fake, fakeTime);

            var firstTask = Task.Run(async () =>
            {
                try
                {
                    await channel.SendAsync([0x01], 5);
                }
                catch (TimeoutException)
                {
                    // Expected: scripted 0-read -> cumulative deadline fires.
                }
            });

            // Latch: wait until the first send is inside the critical section (suspended at the Delay).
            var poll = Stopwatch.StartNew();
            while (channel.ConcurrencyDepth == 0 && poll.Elapsed < TimeSpan.FromSeconds(GuardSeconds))
            {
                await Task.Delay(1);
            }

            Assert.True(channel.ConcurrencyDepth == 1, "First send did not reach the critical section in time.");

            // Second send starts only after the first is proven suspended; it blocks on WaitAsync.
            var secondTask = Task.Run(async () =>
            {
                fake.OnWrite = _ => fake.EnqueueResponse([0xAA, 0xBB]);
                return await channel.SendAsync([0x01], 2);
            });

            // Release the first send (fake time advances -> cumulative deadline fires -> TimeoutException).
            fakeTime.Advance(DefaultTimeout);

            await firstTask.WaitAsync(TimeSpan.FromSeconds(GuardSeconds));
            var secondResult = await secondTask.WaitAsync(TimeSpan.FromSeconds(GuardSeconds));

            Assert.Equal(new byte[] { 0xAA, 0xBB }, secondResult);
            Assert.True(channel.MaxConcurrencyDepth <= 1, $"Max observed {channel.MaxConcurrencyDepth}; expected <= 1.");
        }
    }
}
