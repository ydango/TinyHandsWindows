using Microsoft.Win32;

namespace TinyHands;

/// Registers tinyhands:// links for the current user (HKCU, so no admin rights), pointing at this exe.
/// Browsers ask before opening such a link; Windows then starts TinyHands.exe with the link as its argument.
internal static class UrlScheme
{
    public static void Register() => Register(@"Software\Classes\tinyhands", Environment.ProcessPath!);

    /// The tests register under a key of their own.
    internal static void Register(string keyPath, string exe)
    {
        try
        {
            var command = $"\"{exe}\" \"%1\"";
            using var root = Registry.CurrentUser.CreateSubKey(keyPath);
            using var commandKey = root.CreateSubKey(@"shell\open\command");
            if (commandKey.GetValue(null) as string == command)
            {
                return; // already registered for this exe
            }
            root.SetValue(null, "URL:TinyHands");
            root.SetValue("URL Protocol", "");
            using (var icon = root.CreateSubKey("DefaultIcon")) icon.SetValue(null, $"\"{exe}\",0");
            commandKey.SetValue(null, command);
        }
        catch (Exception e)
        {
            Log.Write($"could not register tinyhands:// links: {e.Message}");
        }
    }
}
