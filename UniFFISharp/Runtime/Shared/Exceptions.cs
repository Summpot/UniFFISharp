using System;

namespace UniFFISharp.Exceptions;

public class UniffiException : Exception
{
    public UniffiException() : base() { }
    public UniffiException(string message) : base(message) { }
    public UniffiException(string message, Exception innerException) : base(message, innerException) { }
}

public class InternalException : UniffiException
{
    public InternalException(string message) : base(message) { }
}
