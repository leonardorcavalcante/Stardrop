using SharpCompress.Archives;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Stardrop.Utilities.Internal;

internal sealed class UpdateBackup
{
    private readonly Dictionary<string,string> copies = new();
    private readonly string root;

    internal UpdateBackup(string backupFolder) =>
        root = Path.Combine(backupFolder, Guid.NewGuid().ToString("N"));

    internal static void Validate(IArchive archive)
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long expanded = 0;
        foreach (var entry in archive.Entries)
        {
            var name = entry.Key?.TrimEnd('/');
            if (string.IsNullOrEmpty(name) || name.Contains('\\') || name.Contains(':') ||
                name.Split('/').Any(p => p is "" or "." or "..") || entry.LinkTarget != null ||
                entry.IsEncrypted || !paths.Add(name))
                throw new InvalidDataException("Archive contains an unsafe or duplicate path.");
            expanded = checked(expanded + entry.Size);
            if (expanded > 4294967296L || paths.Count > 100000 ||
                (Path.GetFileName(name).Equals("manifest.json", StringComparison.OrdinalIgnoreCase) && entry.Size > 1048576))
                throw new InvalidDataException("Archive exceeds installation limits.");
        }
    }

    internal void Capture(string directory)
    {
        directory = Path.GetFullPath(directory);
        if (copies.ContainsKey(directory)) return;
        var backup = Path.Combine(root, copies.Count.ToString(), Path.GetFileName(directory));
        CopyTree(directory, backup);
        copies.Add(directory, backup);
    }

    private static void CopyTree(string source, string destination)
    {
        RejectLink(source);
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.EnumerateFiles(source))
        {
            RejectLink(file);
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)));
        }
        foreach (var child in Directory.EnumerateDirectories(source))
            CopyTree(child, Path.Combine(destination, Path.GetFileName(child)));
    }

    internal static void CheckDestination(string path)
    {
        for (var current = Path.GetFullPath(path); current != null; current = Path.GetDirectoryName(current))
            if (new FileInfo(current).LinkTarget != null)
                throw new InvalidDataException("A destination path contains a symbolic link.");
    }

    private static void RejectLink(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("Automatic updates require ordinary files and directories.");
    }

    internal void PreserveConfigs()
    {
        foreach (var (target, backup) in copies)
            foreach (var file in Directory.EnumerateFiles(backup, "config.json", SearchOption.AllDirectories))
            {
                var destination = Path.Combine(target, Path.GetRelativePath(backup, file));
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Copy(file, destination, true);
            }
    }

    internal void Rollback()
    {
        foreach (var (target, backup) in copies)
        {
            if (Directory.Exists(target)) Directory.Delete(target, true);
            CopyTree(backup, target);
        }
    }
}
