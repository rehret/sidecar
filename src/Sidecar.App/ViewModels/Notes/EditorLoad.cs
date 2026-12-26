namespace Sidecar.App.ViewModels.Notes;

/// <summary>How the editor takes a text: opened without taking focus, ready to type in, re-read at the same place, or locked.</summary>
public enum EditorLoad { Open, Focus, KeepPlace, ReadOnly }
