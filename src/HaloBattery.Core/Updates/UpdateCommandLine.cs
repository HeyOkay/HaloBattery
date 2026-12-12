using System.Text;

namespace HaloBattery.Core.Updates;

/// <summary>Windows CRT argument quoting; preserve absolute volume/UNC roots when normalizing profile paths.</summary>
public static class UpdateCommandLine
{
    public static string NormalizePath(string path)
    {
        string full=Path.GetFullPath(path);
        string? root=Path.GetPathRoot(full);
        // UNC GetPathRoot may omit its terminator; retain one for every absolute volume/share root.
        if(!string.IsNullOrEmpty(root) && string.Equals(
            full.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar),
            root.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar),StringComparison.OrdinalIgnoreCase))
            return Path.EndsInDirectorySeparator(root)?root:root+Path.DirectorySeparatorChar;
        return Path.TrimEndingDirectorySeparator(full);
    }
    public static string QuoteArgument(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var result=new StringBuilder("\"");int slashes=0;
        foreach(char character in value)
        {
            if(character=='\\'){slashes++;continue;}
            if(character=='"')result.Append('\\',slashes*2+1).Append('"');
            else result.Append('\\',slashes).Append(character);
            slashes=0;
        }
        return result.Append('\\',slashes*2).Append('"').ToString();
    }
    public static string RestartArguments(string profileDirectory) => "--profile-dir "+QuoteArgument(NormalizePath(profileDirectory));
}
