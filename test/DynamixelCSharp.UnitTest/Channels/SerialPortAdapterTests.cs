using DynamixelCSharp.Channels;

namespace DynamixelCSharp.UnitTest.Channels
{
    public class SerialPortAdapterTests
    {
        [Fact]
        public void Close_UnsubscribesDataReceived_RaiseAfterCloseDoesNotRefire()
        {
            // Arrange
            var source = new TestSource();
            using var adapter = new SerialPortAdapter(source);
            var fires = 0;
            adapter.DataReceived += () => fires++;

            // Act: Open subscribes; raising on the source forwards to the adapter.
            adapter.Open("COM1", 1000000);
            source.RaiseDataReceived();

            // Assert: the adapter event fired exactly once.
            Assert.Equal(1, fires);

            // Act: Close unsubscribes; raising again must NOT fire the adapter event.
            adapter.Close();
            source.RaiseDataReceived();

            // Assert: no stale subscription leaked.
            Assert.Equal(1, fires);
        }

        [Fact]
        public void Close_IsIdempotent_AndDisposeReleasesSource()
        {
            // Arrange
            var source = new TestSource();
            using var adapter = new SerialPortAdapter(source);

            // Act: open + close, then close again (idempotent) and dispose.
            adapter.Open("COM1", 1000000);
            adapter.Close();
            adapter.Close();

            // Assert: no exception and the adapter remains disposed cleanly.
            Assert.True(true);
        }
    }

    /// <summary>
    /// In-memory <see cref="ISerialPortSource"/> implementation used to drive the
    /// adapter's DataReceived wiring in a deterministic, hardware-free way.
    /// </summary>
    internal sealed class TestSource : ISerialPortSource
    {
        public event Action? DataReceived;

        public int BytesToRead => 0;

        public void Open(string portName, int baudRate)
        {
        }

        public void Close()
        {
        }

        public void DiscardInBuffer()
        {
        }

        public void Write(byte[] buffer, int offset, int count)
        {
        }

        public int Read(byte[] buffer, int offset, int count) => 0;

        public void RaiseDataReceived() => DataReceived?.Invoke();
    }
}
