namespace Sidecar.Core.Sharing;

/// <summary>A shared game file that can't be opened, with why in words for the person opening it.</summary>
public sealed class SharedGameException(string message) : Exception(message);
