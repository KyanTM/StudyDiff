using CommunityToolkit.Mvvm.ComponentModel;
using StudyDiff.Storage;

namespace StudyDiff.Desktop;

public partial class ShellModel : ObservableObject
{
    [ObservableProperty]
    private string heading = "Study workspace";

    [ObservableProperty]
    private string location = "StudyDiff";

    [ObservableProperty]
    private string status = "Ready";

    [ObservableProperty]
    private bool open;

    [ObservableProperty]
    private bool busy;
    public Workspace? Workspace { get; private set; }

    public void Use(Workspace workspace)
    {
        Workspace = workspace;
        Location = workspace.Info.Name;
        Open = true;
        Status = "Saved locally";
    }
}
