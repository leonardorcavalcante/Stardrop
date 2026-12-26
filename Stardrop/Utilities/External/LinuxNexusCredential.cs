using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading.Tasks;

namespace Stardrop.Utilities.External;

internal static class LinuxNexusCredential
{
    internal static async Task<string?> Run(string operation, string? value = null)
    {
        var start = new ProcessStartInfo("secret-tool")
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(operation);
        if (operation == "store") start.ArgumentList.Add("--label=Stardrop Nexus Mods");
        start.ArgumentList.Add("application");
        start.ArgumentList.Add("stardrop");
        start.ArgumentList.Add("service");
        start.ArgumentList.Add("nexusmods");
        try
        {
            using var process = Process.Start(start)!;
            if (value != null) await process.StandardInput.WriteAsync(value);
            process.StandardInput.Close();
            var output = await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();
            return process.ExitCode == 0 ? output.TrimEnd() : null;
        }
        catch (Win32Exception) { return null; }
    }
}
