using System.Diagnostics;
using System.Text;
using Robust.LoaderApi;

namespace Robuster.Loader;

internal sealed class RedialApi : IRedialApi
{
    private readonly string _launcher;

    public RedialApi(string launcher)
    {
        _launcher = launcher;
    }

    public void Redial(Uri uri, string text = "")
    {
        var reasonCommand = "R" + Convert.ToHexString(Encoding.UTF8.GetBytes(text));
        var connectCommand = "C" + Convert.ToHexString(Encoding.UTF8.GetBytes(uri.ToString()));

        var startInfo = new ProcessStartInfo
        {
            FileName = _launcher,
            UseShellExecute = false,
            ArgumentList =
            {
                "--commands",
                ":RedialWait",
                reasonCommand,
                connectCommand
            }
        };

        Process.Start(startInfo);
    }
}
