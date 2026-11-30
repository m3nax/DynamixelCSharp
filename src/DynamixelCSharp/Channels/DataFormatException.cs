using System;
using System.Runtime.Serialization;

namespace DynamixelCSharp.Channels
{
    /// <summary>
    /// Exception thrown when the received data packet does not conform to expected boundaries or formats.
    /// </summary>
    [Serializable]
    public class DataFormatException : Exception
    {
        public DataFormatException() { }
        public DataFormatException(string message) : base(message) { }
        public DataFormatException(string message, Exception inner) : base(message, inner) { }
        protected DataFormatException(SerializationInfo info, StreamingContext context) : base(info, context) { }
    }
}