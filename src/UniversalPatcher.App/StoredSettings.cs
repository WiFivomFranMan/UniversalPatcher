namespace UniversalPatcher.App;

/// <summary>Changes the settings and stores them for the next time.</summary>
internal static class StoredSettings
{
    /// <returns>Why the change could not be stored, or "".</returns>
    public static string Change(Action<UpatcherSettings> change)
    {
        change(Upatcher.AppSettings);
        try
        {
            Upatcher.AppSettings.Save();
            return "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "This choice only counts until the program closes, because it could not be stored: " + ex.Message;
        }
    }
}
