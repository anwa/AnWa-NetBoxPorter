namespace AnWa.NetBoxPorter.Core.Schema;

/// <summary>The OpenAPI schema cannot be read, or a selection does not match it. The message is meant for the user.</summary>
public sealed class SchemaException(string message, Exception? innerException = null) : Exception(message, innerException);
