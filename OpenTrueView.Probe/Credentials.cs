using System.Text;

namespace OpenTrueView.Probe;

/// <summary>
/// Keeps camera passwords out of argv and shell history. Command line arguments are
/// visible to every process on the box, so prefer the env vars or the masked prompt.
/// </summary>
public static class Credentials
{
    public static (string User, string Pass) Resolve(string? userArg, string? passArg)
    {
        var user = userArg
            ?? Environment.GetEnvironmentVariable("CAM_USER")
            ?? Prompt("Username: ");

        var pass = passArg
            ?? Environment.GetEnvironmentVariable("CAM_PASS")
            ?? PromptMasked("Password: ");

        return (user, pass);
    }

    private static string Prompt(string label)
    {
        Console.Write(label);
        return Console.ReadLine() ?? "";
    }

    public static string PromptMasked(string label)
    {
        Console.Write(label);

        if (Console.IsInputRedirected)
            return Console.ReadLine() ?? "";

        var buffer = new StringBuilder();
        while (true)
        {
            var key = Console.ReadKey(intercept: true);

            if (key.Key == ConsoleKey.Enter) break;

            if (key.Key == ConsoleKey.Backspace)
            {
                if (buffer.Length > 0) buffer.Length--;
                continue;
            }

            if (!char.IsControl(key.KeyChar)) buffer.Append(key.KeyChar);
        }

        Console.WriteLine();
        return buffer.ToString();
    }
}
