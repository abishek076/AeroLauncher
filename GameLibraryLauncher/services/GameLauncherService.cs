using MinimalGameLauncher.Models;
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace MinimalGameLauncher.Services
{
    public enum LaunchStatus
    {
        Launched,
        FileNotFound,
        CanceledByUser,
        AlreadyRunning,
        Error
    }

    public record LaunchResult(LaunchStatus Status, string? ErrorMessage = null, bool TracksSession = true);

    public class GameLauncherService
    {
        private readonly Func<ProcessStartInfo, Process?> _processStarter;
        private readonly Func<string, bool> _fileExists;
        private readonly Func<string, bool> _isDirectoryProcessRunning;
        private readonly TimeSpan _bootstrapGracePeriod;
        private readonly TimeSpan _sessionPollInterval;

        private readonly object _sessionLock = new();
        private bool _isSessionActive;
        private CancellationTokenSource? _sessionCts;

        public bool IsSessionActive
        {
            get { lock (_sessionLock) return _isSessionActive; }
        }

        public event Action? GameExited;

        public GameLauncherService(
            Func<ProcessStartInfo, Process?>? processStarter = null,
            Func<string, bool>? fileExists = null,
            Func<string, bool>? isDirectoryProcessRunning = null,
            TimeSpan? bootstrapGracePeriod = null,
            TimeSpan? sessionPollInterval = null)
        {
            _processStarter = processStarter ?? Process.Start;
            _fileExists = fileExists ?? File.Exists;
            _isDirectoryProcessRunning = isDirectoryProcessRunning ?? HasRunningProcessInDirectory;
            _bootstrapGracePeriod = bootstrapGracePeriod ?? TimeSpan.FromSeconds(3);
            _sessionPollInterval = sessionPollInterval ?? TimeSpan.FromMilliseconds(1500);
        }

        public LaunchResult Launch(GameItem game)
        {
            if (game == null || string.IsNullOrWhiteSpace(game.ExecutablePath) || !_fileExists(game.ExecutablePath))
            {
                return new LaunchResult(LaunchStatus.FileNotFound, "Game executable or image file could not be found.", TracksSession: false);
            }

            string extension = Path.GetExtension(game.ExecutablePath).ToLowerInvariant();

            if (extension == ".iso")
            {
                try
                {
                    var isoStartInfo = new ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        Arguments = $"-Command \"Mount-DiskImage -ImagePath '{game.ExecutablePath}'\"",
                        CreateNoWindow = true
                    };
                    _processStarter(isoStartInfo);
                    return new LaunchResult(LaunchStatus.Launched, TracksSession: false);
                }
                catch (Exception ex)
                {
                    return new LaunchResult(LaunchStatus.Error, ex.Message, TracksSession: false);
                }
            }

            CancellationTokenSource cts;
            lock (_sessionLock)
            {
                if (_isSessionActive)
                {
                    return new LaunchResult(LaunchStatus.AlreadyRunning, "A game session is already running.", TracksSession: false);
                }

                _isSessionActive = true;
                _sessionCts?.Cancel();
                _sessionCts?.Dispose();
                cts = new CancellationTokenSource();
                _sessionCts = cts;
            }

            try
            {
                string? gameDirectory = Path.GetDirectoryName(game.ExecutablePath);
                var startInfo = new ProcessStartInfo
                {
                    FileName = game.ExecutablePath,
                    WorkingDirectory = gameDirectory ?? string.Empty,
                    UseShellExecute = true
                };

                Process? gameProcess = _processStarter(startInfo);
                _ = MonitorGameSessionAsync(gameProcess, gameDirectory, extension, cts.Token);

                return new LaunchResult(LaunchStatus.Launched, TracksSession: true);
            }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
            {
                ResetSessionState();
                return new LaunchResult(LaunchStatus.CanceledByUser, TracksSession: false);
            }
            catch (Exception ex)
            {
                ResetSessionState();
                return new LaunchResult(LaunchStatus.Error, ex.Message, TracksSession: false);
            }
        }

        public void ForceEndSession()
        {
            ResetSessionState();
        }

        private void ResetSessionState()
        {
            lock (_sessionLock)
            {
                _isSessionActive = false;
                _sessionCts?.Cancel();
                _sessionCts?.Dispose();
                _sessionCts = null;
            }
        }

        private async Task MonitorGameSessionAsync(
            Process? initialProcess,
            string? gameDirectory,
            string extension,
            CancellationToken cancellationToken)
        {
            try
            {
                if (initialProcess != null)
                {
                    try
                    {
                        await initialProcess.WaitForExitAsync(cancellationToken);
                    }
                    catch (InvalidOperationException)
                    {
                        // Process exited before WaitForExitAsync attached
                    }
                    finally
                    {
                        initialProcess.Dispose();
                    }
                }

                // Grace period for wrapper/bootstrapper binaries to spawn the real game process
                if (_bootstrapGracePeriod > TimeSpan.Zero)
                {
                    await Task.Delay(_bootstrapGracePeriod, cancellationToken);
                }

                bool canMonitorDirectory =
                    extension != ".lnk" &&
                    !string.IsNullOrWhiteSpace(gameDirectory);

                while (canMonitorDirectory &&
                       !cancellationToken.IsCancellationRequested &&
                       _isDirectoryProcessRunning(gameDirectory!))
                {
                    await Task.Delay(_sessionPollInterval, cancellationToken);
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            finally
            {
                lock (_sessionLock)
                {
                    _isSessionActive = false;
                }
            }

            if (!cancellationToken.IsCancellationRequested)
            {
                GameExited?.Invoke();
            }
        }

        private static bool HasRunningProcessInDirectory(string directoryPath)
        {
            string normalizedDir = Path.GetFullPath(directoryPath)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                + Path.DirectorySeparatorChar;

            int currentPid = Environment.ProcessId;
            Process[] processes = Process.GetProcesses();

            try
            {
                foreach (Process proc in processes)
                {
                    if (proc.Id == currentPid)
                        continue;

                    try
                    {
                        string? modulePath = proc.MainModule?.FileName;
                        if (!string.IsNullOrWhiteSpace(modulePath) &&
                            modulePath.StartsWith(normalizedDir, StringComparison.OrdinalIgnoreCase))
                        {
                            return true;
                        }
                    }
                    catch
                    {
                        // Ignore elevated/system processes or processes that exited mid-scan
                    }
                }

                return false;
            }
            finally
            {
                foreach (Process proc in processes)
                {
                    proc.Dispose();
                }
            }
        }
    }
}