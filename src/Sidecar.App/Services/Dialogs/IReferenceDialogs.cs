namespace Sidecar.App.Services.Dialogs;

/// <summary>The form for a reference item. An interface so view models don't touch windows.</summary>
public interface IReferenceDialogs
{
    /// <summary>Asks for a reference item's title, group and source, and what it becomes when there's a choice.</summary>
    Task<ReferenceAnswer?> EditReference(ReferenceForm form);
}
