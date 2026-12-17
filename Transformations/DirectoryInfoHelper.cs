/// <summary>
/// Extension methods for the DirectoryInfo class
/// </summary>
public static class DirectoryInfoHelper
{
    #region Methods

    /// <summary>
    /// Copies the entire directory to another one. Directory links within the source or destination tree are rejected.
    /// </summary>
    /// <param name="sourceDirectory">The source directory.</param>
    /// <param name="targetDirectoryPath">The target directory path.</param>
    /// <returns>The result.</returns>
    public static DirectoryInfo CopyTo(this DirectoryInfo sourceDirectory, string targetDirectoryPath)
    {
        var targetDirectory = new DirectoryInfo(targetDirectoryPath);
        CopyTo(sourceDirectory, targetDirectory);
        return targetDirectory;
    }

    /// <summary>
    /// Copies the entire directory to another one. Directory links within the source or destination tree are rejected.
    /// </summary>
    /// <param name="sourceDirectory">The source directory.</param>
    /// <param name="targetDirectory">The target directory.</param>
    /// <exception cref="ArgumentException">The destination is the source or is inside it.</exception>
    /// <exception cref="IOException">A link in the copied tree is encountered or an I/O operation fails.</exception>
    public static void CopyTo(this DirectoryInfo sourceDirectory, DirectoryInfo targetDirectory)
    {
        ArgumentNullException.ThrowIfNull(sourceDirectory);
        ArgumentNullException.ThrowIfNull(targetDirectory);

        var sourcePath = ResolveDirectoryPath(sourceDirectory.FullName);
        var targetPath = ResolveDirectoryPath(targetDirectory.FullName);
        EnsureOutsideSource(sourcePath, targetPath);
        RejectReparsePointsInPath(sourcePath);
        RejectReparsePointsInPath(targetPath);

        // Inspect the complete tree before creating anything. Links can lead back into
        // the source or redirect writes outside the requested destination.
        var directories = new List<(string Source, string Target)>();
        var files = new List<(string Source, string Target)>();
        var pending = new Stack<(string Source, string Target)>();
        pending.Push((sourcePath, targetPath));
        while (pending.Count > 0)
        {
            var (source, target) = pending.Pop();
            EnsureOutsideSource(sourcePath, target);
            RejectReparsePointsInPath(target);
            var directory = new DirectoryInfo(source);
            directories.Add((source, target));
            foreach (var child in directory.GetDirectories())
            {
                RejectReparsePointsInPath(child.FullName);
                pending.Push((child.FullName, Path.Combine(target, child.Name)));
            }

            foreach (var file in directory.GetFiles())
            {
                RejectReparsePointsInPath(file.FullName);
                var destination = Path.Combine(target, file.Name);
                EnsureOutsideSource(sourcePath, destination);
                RejectReparsePointsInPath(destination);
                files.Add((file.FullName, destination));
            }
        }

        foreach (var (_, target) in directories)
        {
            Directory.CreateDirectory(target);
        }

        foreach (var (source, target) in files)
        {
            File.Copy(source, target);
        }
    }

    private static string ResolveDirectoryPath(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var root = Path.GetPathRoot(fullPath)!;
        var current = root;
        foreach (var segment in fullPath.Substring(root.Length).Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries))
        {
            current = Path.Combine(current, segment);
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                {
                    var resolved = new DirectoryInfo(current).ResolveLinkTarget(returnFinalTarget: true);
                    if (resolved == null || !resolved.Exists)
                        throw new IOException($"Cannot resolve directory link: {current}");
                    current = resolved.FullName;
                }
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }

        return Path.TrimEndingDirectorySeparator(current);
    }
    private static void EnsureOutsideSource(string source, string target)
    {
        var comparison = (OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var normalizedTarget = Path.TrimEndingDirectorySeparator(Path.GetFullPath(target));
        var prefix = Path.EndsInDirectorySeparator(source) ? source : source + Path.DirectorySeparatorChar;
        if (string.Equals(source, normalizedTarget, comparison) || normalizedTarget.StartsWith(prefix, comparison))
        {
            throw new ArgumentException("The destination must be outside the source directory.", nameof(target));
        }
    }

    private static void RejectReparsePointsInPath(string path)
    {
        for (string? current = Path.GetFullPath(path); current != null; current = Path.GetDirectoryName(current))
        {
            try
            {
                if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                {
                    throw new IOException($"Directory copies do not follow reparse points: {current}");
                }
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
    }

    /// <summary>
    /// Searches the provided directory recursively and returns the first file matching the provided pattern.
    /// </summary>
    /// <remarks>Directory links and other reparse points are skipped.</remarks>
    /// <param name = "directory">The directory.</param>
    /// <param name = "pattern">The pattern.</param>
    /// <returns>The found file</returns>
    /// <example>
    /// <code>
    /// var directory = new DirectoryInfo(@"c:\");
    /// var file = directory.FindFileRecursive("win.ini");
    /// </code>
    /// </example>
    public static FileInfo? FindFileRecursive(this DirectoryInfo directory, string pattern)
        => FindFileRecursiveCore(directory, current => current.GetFiles(pattern).FirstOrDefault());

    /// <summary>
    /// Searches recursively for the first matching file. Directory links and other
    /// reparse points are skipped.
    /// </summary>
    /// <param name="directory">The directory.</param>
    /// <param name="predicate">The file predicate.</param>
    /// <returns>The found file, or null if no file matches.</returns>
    public static FileInfo? FindFileRecursive(this DirectoryInfo directory, Func<FileInfo, bool> predicate)
        => FindFileRecursiveCore(directory, current => current.GetFiles().FirstOrDefault(predicate));

    private static FileInfo? FindFileRecursiveCore(DirectoryInfo directory, Func<DirectoryInfo, FileInfo?> find)
    {
        var pending = new Stack<DirectoryInfo>();
        pending.Push(directory);
        while (pending.Count > 0)
        {
            DirectoryInfo current = pending.Pop();
            if ((current.Attributes & FileAttributes.ReparsePoint) != 0) continue;
            FileInfo? match = find(current);
            if (match != null) return match;

            DirectoryInfo[] children = current.GetDirectories();
            for (int i = children.Length - 1; i >= 0; i--)
                if ((children[i].Attributes & FileAttributes.ReparsePoint) == 0) pending.Push(children[i]);
        }
        return null;
    }

    /// <summary>
    /// Gets all files in the directory matching one of the several (!) supplied patterns (instead of just one in the regular implementation).
    /// </summary>
    /// <param name = "directory">The directory.</param>
    /// <param name = "patterns">The patterns.</param>
    /// <returns>The matching files</returns>
    /// <remarks>
    /// This methods is quite perfect to be used in conjunction with the newly created FileInfo-Array extension methods.
    /// </remarks>
    /// <example>
    /// <code>
    /// var files = directory.GetFiles("*.txt", "*.xml");
    /// </code>
    /// </example>
    public static FileInfo[] GetFiles(this DirectoryInfo directory, params string[] patterns)
    {
        var files = new List<FileInfo>();
        var seen = new HashSet<string>((OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()) ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        foreach (var pattern in patterns)
        {
            foreach (var file in directory.GetFiles(pattern))
            {
                if (seen.Add(Path.GetFullPath(file.FullName))) files.Add(file);
            }
        }

        return files.ToArray();
    }

    #endregion Methods
}