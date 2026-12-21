namespace CopyApp.Core.Data;

public static class DatabasePathResolver
{
    public const string DefaultDatabaseFileName = "copyapp.db";
    public const string PointerFileName = "db_path.txt";
    public const string EnvVarName = "COPYAPP_DB_PATH";

    public static string GetBootstrapFolder(string? explicitFolder = null)
    {
        var baseFolder = !string.IsNullOrWhiteSpace(explicitFolder)
            ? explicitFolder
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CopyApp");
        Directory.CreateDirectory(baseFolder);
        return baseFolder;
    }

    public static string GetPointerFilePath(string? explicitFolder = null)
    {
        return Path.Combine(GetBootstrapFolder(explicitFolder), PointerFileName);
    }

    public static void SaveCustomDatabasePath(string newDatabasePath, string? explicitFolder = null)
    {
        var pointerPath = GetPointerFilePath(explicitFolder);
        File.WriteAllText(pointerPath, newDatabasePath.Trim());
    }

    public static string Resolve(string? explicitFolder = null)
    {
        var envPath = Environment.GetEnvironmentVariable(EnvVarName);
        if (!string.IsNullOrWhiteSpace(envPath))
        {
            var envDir = Path.GetDirectoryName(envPath);
            if (!string.IsNullOrWhiteSpace(envDir))
            {
                Directory.CreateDirectory(envDir);
            }
            return envPath;
        }

        var baseFolder = GetBootstrapFolder(explicitFolder);
        var pointerPath = Path.Combine(baseFolder, PointerFileName);
        if (File.Exists(pointerPath))
        {
            try
            {
                var customPath = File.ReadAllText(pointerPath).Trim();
                if (!string.IsNullOrWhiteSpace(customPath))
                {
                    var customDir = Path.GetDirectoryName(customPath);
                    if (!string.IsNullOrWhiteSpace(customDir))
                    {
                        Directory.CreateDirectory(customDir);
                        return customPath;
                    }
                }
            }
            catch
            {
                // Fall back to default location if custom path is inaccessible.
            }
        }

        return Path.Combine(baseFolder, DefaultDatabaseFileName);
    }

    public static string BuildConnectionString(string databasePath)
    {
        var builder = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadWriteCreate,
            Cache = Microsoft.Data.Sqlite.SqliteCacheMode.Shared,
            DefaultTimeout = 5
        };
        return builder.ToString();
    }
}
