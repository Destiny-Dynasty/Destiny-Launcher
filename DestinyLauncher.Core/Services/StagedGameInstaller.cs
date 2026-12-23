using System.Security.Cryptography;
using CmlLib.Core;
using CmlLib.Core.Files;
using CmlLib.Core.Installers;

namespace DestinyLauncher.Services;

// Keep unfinished first downloads away from final paths, especially Fabric jars
// without size or checksum metadata. CmlLib owns special post-install tasks.
internal sealed class StagedGameInstaller(IGameInstaller inner, IProgress<(string, double)> progress) : IGameInstaller
{
    public async ValueTask Install(IEnumerable<GameFile> files, IProgress<InstallerProgressChangedEventArgs>? events,
        IProgress<ByteProgress>? bytes, CancellationToken token)
    {
        var staged = new Dictionary<string, GameFile>(FileSystemPathPolicy.Comparer);
        var batch = new List<GameFile>();
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(file.Path) || string.IsNullOrEmpty(file.Url) || File.Exists(file.Path)
                || file.UpdateTask?.Any() == true)
            {
                batch.Add(file);
                continue;
            }
            if (staged.ContainsKey(file.Path)) continue;
            var temporary = Path.Combine(Path.GetDirectoryName(file.Path)!, $".destiny-{Guid.NewGuid():N}.part");
            var copy = file with { Path = temporary };
            staged.Add(file.Path, copy);
            batch.Add(copy);
        }

        try
        {
            try
            {
                await inner.Install(batch, events, bytes, token).ConfigureAwait(false);
                await LaunchControl.CheckpointAsync(progress, token);
            }
            catch (Exception error) when (token.IsCancellationRequested)
            {
                // A canceled parallel batch may contain complete files. Only trust
                // content whose digest matches the original Minecraft metadata.
                if (progress is LaunchControl control)
                {
                    var verified = new List<(string source, string target)>();
                    long size = 0;
                    foreach (var (target, file) in staged)
                    {
                        if (!File.Exists(file.Path) || file.Hash?.Length != 40) continue;
                        await using var input = File.OpenRead(file.Path);
                        if (file.Size > 0 && input.Length != file.Size) continue;
                        var digest = Convert.ToHexString(await SHA1.HashDataAsync(input));
                        if (!digest.Equals(file.Hash, StringComparison.OrdinalIgnoreCase)) continue;
                        size += input.Length;
                        verified.Add((file.Path, target));
                    }
                    if (size > 0 && await control.KeepAsync(size))
                        foreach (var (source, target) in verified)
                            if (!File.Exists(target)) File.Move(source, target);
                }
                throw new OperationCanceledException("Descarga de Minecraft cancelada.", error, token);
            }

            foreach (var (target, file) in staged)
            {
                if (!File.Exists(file.Path) || (file.Size > 0 && new FileInfo(file.Path).Length != file.Size))
                    throw new InvalidDataException($"Descarga incompleta de {file.Name}.");
                File.Move(file.Path, target);
            }
        }
        finally
        {
            foreach (var file in staged.Values)
                if (File.Exists(file.Path)) File.Delete(file.Path);
        }
    }
}
