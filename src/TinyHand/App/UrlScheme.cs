using Microsoft.Win32;

namespace TinyHand;

/// Registers tinyhand:// links for the current user (HKCU, so no admin rights), pointing at this exe.
/// Browsers ask before opening such a link; Windows then starts TinyHand.exe with the link as its argument.
internal static class UrlScheme
{
    public static void Register()
    {
        try
        {
            var exe = Environment.ProcessPath!;
            var command = $"\"{exe}\" \"%1\"";
            using var root = Registry.CurrentUser.CreateSubKey(@"Software\Classes\tinyhand");
            using var commandKey = root.CreateSubKey(@"shell\open\command");
            if (commandKey.GetValue(null) as string == command)
            {
                return; // already registered for this exe
            }
            root.SetValue(null, "URL:TinyHand");
            root.SetValue("URL Protocol", "");
            using (var icon = root.CreateSubKey("DefaultIcon")) icon.SetValue(null, $"\"{exe}\",0");
            commandKey.SetValue(null, command);
        }
        catch (Exception e)
        {
            Log.Write($"could not register tinyhand:// links: {e.Message}");
        }
    }
}
