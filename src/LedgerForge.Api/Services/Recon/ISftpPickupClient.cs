using Renci.SshNet;

namespace LedgerForge.Api.Services.Recon;

/// <summary>
/// Managed file transfer (MFT) pickup abstraction built from primitives,
/// not MOVEit product experience.
/// </summary>
public interface ISftpPickupClient
{
    Task<IReadOnlyList<string>> ListPendingStatementFilesAsync(CancellationToken cancellationToken);
    Task<byte[]> DownloadFileBytesAsync(string fileName, CancellationToken cancellationToken);
    Task UploadFileBytesAsync(string fileName, byte[] content, CancellationToken cancellationToken);
    Task ArchiveRemoteFileAsync(string fileName, CancellationToken cancellationToken);
}

public sealed class LocalDirectorySftpPickupClient : ISftpPickupClient
{
    private readonly string _inboxDirectory;
    private readonly string _archiveDirectory;

    public LocalDirectorySftpPickupClient(string rootDirectory)
    {
        _inboxDirectory = Path.Combine(rootDirectory, "inbox");
        _archiveDirectory = Path.Combine(rootDirectory, "archive");
        Directory.CreateDirectory(_inboxDirectory);
        Directory.CreateDirectory(_archiveDirectory);
    }

    public Task<IReadOnlyList<string>> ListPendingStatementFilesAsync(CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_inboxDirectory);
        var files = Directory.GetFiles(_inboxDirectory, "*.csv")
            .Select(Path.GetFileName)
            .Where(name => !string.IsNullOrWhiteSpace(name) && File.Exists(Path.Combine(_inboxDirectory, $"{name}.sha256")))
            .Cast<string>()
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToList();
        return Task.FromResult<IReadOnlyList<string>>(files);
    }

    public async Task<byte[]> DownloadFileBytesAsync(string fileName, CancellationToken cancellationToken)
    {
        var path = Path.Combine(_inboxDirectory, Path.GetFileName(fileName));
        if (!File.Exists(path))
        {
            throw new FileNotFoundException($"File '{fileName}' not found in local MFT inbox.", path);
        }
        return await File.ReadAllBytesAsync(path, cancellationToken);
    }

    public async Task UploadFileBytesAsync(string fileName, byte[] content, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_inboxDirectory);
        var path = Path.Combine(_inboxDirectory, Path.GetFileName(fileName));
        await File.WriteAllBytesAsync(path, content, cancellationToken);
    }

    public Task ArchiveRemoteFileAsync(string fileName, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_archiveDirectory);
        var safeName = Path.GetFileName(fileName);
        var source = Path.Combine(_inboxDirectory, safeName);
        if (File.Exists(source))
        {
            File.Move(source, Path.Combine(_archiveDirectory, safeName), overwrite: true);
        }
        var sidecar = $"{source}.sha256";
        if (File.Exists(sidecar))
        {
            File.Move(sidecar, Path.Combine(_archiveDirectory, $"{safeName}.sha256"), overwrite: true);
        }
        return Task.CompletedTask;
    }
}

public sealed class SshNetSftpPickupClient(
    string host,
    int port,
    string username,
    string password,
    string remoteInboxPath) : ISftpPickupClient
{
    public Task<IReadOnlyList<string>> ListPendingStatementFilesAsync(CancellationToken cancellationToken)
    {
        return Task.Run<IReadOnlyList<string>>(() =>
        {
            using var client = new SftpClient(host, port, username, password);
            client.ConnectionInfo.Timeout = TimeSpan.FromSeconds(5);
            client.Connect();
            try
            {
                var entries = client.ListDirectory(remoteInboxPath).ToList();
                var names = new HashSet<string>(entries.Where(e => e.IsRegularFile).Select(e => e.Name), StringComparer.Ordinal);
                return names
                    .Where(n => n.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) && names.Contains($"{n}.sha256"))
                    .OrderBy(n => n, StringComparer.Ordinal)
                    .ToList();
            }
            finally
            {
                if (client.IsConnected) client.Disconnect();
            }
        }, cancellationToken);
    }

    public Task<byte[]> DownloadFileBytesAsync(string fileName, CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            using var client = new SftpClient(host, port, username, password);
            client.ConnectionInfo.Timeout = TimeSpan.FromSeconds(5);
            client.Connect();
            try
            {
                var remoteFile = $"{remoteInboxPath.TrimEnd('/')}/{Path.GetFileName(fileName)}";
                using var ms = new MemoryStream();
                client.DownloadFile(remoteFile, ms);
                return ms.ToArray();
            }
            finally
            {
                if (client.IsConnected) client.Disconnect();
            }
        }, cancellationToken);
    }

    public Task UploadFileBytesAsync(string fileName, byte[] content, CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            using var client = new SftpClient(host, port, username, password);
            client.ConnectionInfo.Timeout = TimeSpan.FromSeconds(5);
            client.Connect();
            try
            {
                var remoteFile = $"{remoteInboxPath.TrimEnd('/')}/{Path.GetFileName(fileName)}";
                using var ms = new MemoryStream(content);
                client.UploadFile(ms, remoteFile, canOverride: true);
            }
            finally
            {
                if (client.IsConnected) client.Disconnect();
            }
        }, cancellationToken);
    }

    public Task ArchiveRemoteFileAsync(string fileName, CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            using var client = new SftpClient(host, port, username, password);
            client.ConnectionInfo.Timeout = TimeSpan.FromSeconds(5);
            client.Connect();
            try
            {
                var basePath = remoteInboxPath.TrimEnd('/');
                var safeName = Path.GetFileName(fileName);
                var csvPath = $"{basePath}/{safeName}";
                var shaPath = $"{csvPath}.sha256";
                if (client.Exists(csvPath)) client.DeleteFile(csvPath);
                if (client.Exists(shaPath)) client.DeleteFile(shaPath);
            }
            finally
            {
                if (client.IsConnected) client.Disconnect();
            }
        }, cancellationToken);
    }
}
