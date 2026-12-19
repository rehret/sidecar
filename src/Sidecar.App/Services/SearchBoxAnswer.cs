namespace Sidecar.App.Services;

/// <summary>What a page says about a search box on it.</summary>
/// <param name="Form">The address its search goes to, with the name's place open.</param>
/// <param name="Text">What's typed in it.</param>
/// <param name="At">The page's own address.</param>
/// <param name="Heading">The page's heading, which tends to be the name of what it's about.</param>
public sealed record SearchBoxAnswer(string? Form, string? Text, string? At, string? Heading = null);
