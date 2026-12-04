namespace TaskOrganizer.Web;

/// <summary>
/// Where the app keeps its data on this machine: one folder outside the repository, holding the
/// database, its backups, the encrypted tokens and the Slack log. A published copy and a copy run
/// from the repository both use it, so there is only ever one set of real data.
/// </summary>
public static class AppPaths
{
    public const string DatabaseFileName = "taskorganizer.db";

    public static string DataFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TaskOrganizer");

    public static string DefaultDatabasePath => Path.Combine(DataFolder, DatabaseFileName);
}
