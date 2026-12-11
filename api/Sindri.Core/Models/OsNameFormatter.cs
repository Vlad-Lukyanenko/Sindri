using System.Text.RegularExpressions;

namespace Sindri.Core.Models;

/// <summary>Compacts PRETTY_NAME strings ("Debian GNU/Linux 13 (trixie)") to "Debian 13".</summary>
public static class OsNameFormatter
{
    public static string? Short(string? pretty)
    {
        if (string.IsNullOrWhiteSpace(pretty)) return null;
        var name = pretty.Trim();
        var m = Regex.Match(name, @"^(?<d>[A-Za-z][A-Za-z ]*?)(?:\s+GNU/Linux|\s+Linux)?(?:\s+Server)?\s+(?<v>\d+(?:\.\d+)?)");
        if (!m.Success) return name.Length > 16 ? name[..16].TrimEnd() : name;
        var distro = m.Groups["d"].Value.Trim();
        distro = distro switch
        {
            "Rocky" or "Rocky Linux" => "Rocky",
            _ => distro
        };
        var version = m.Groups["v"].Value;
        // Ubuntu keeps YY.MM; others use the major version only.
        if (!distro.Equals("Ubuntu", StringComparison.OrdinalIgnoreCase) && version.Contains('.'))
            version = version[..version.IndexOf('.')];
        return $"{distro} {version}";
    }
}
