using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using WireBound.Core.Data;

namespace WireBound.Tests.Views;

[NotInParallel("DesktopStartup")]
public class StartupSmokeTests
{
    [Test]
    [Timeout(90_000)]
    public async Task DesktopStartup_OpensDashboard(CancellationToken cancellationToken)
    {
        var executable = Environment.GetEnvironmentVariable("WIREBOUND_STARTUP_TEST_EXECUTABLE") ?? BuiltExecutable;
        var (logs, diagnostics) = await RunDesktopAsync(executable, existingProfile: false, firstRun: false,
            updateRestart: false, checkMemory: false, cancellationToken);

        logs.Should().NotContain("Showed first-install welcome dialog", diagnostics)
            .And.NotContain("Showed What's New dialog", diagnostics);
    }

    [Test]
    [Arguments(false, false)]
    [Arguments(true, false)]
    [Arguments(true, true)]
    [Timeout(90_000)]
    public async Task DesktopStartup_RendersDashboardAndShutsDownWithoutErrors(
        bool existingProfile, bool updateRestart, CancellationToken cancellationToken)
    {
        // A newer installer may report first-run again for an existing profile.
        // Both lifecycle flags can also be present on an update restart.
        var (logs, diagnostics) = await RunDesktopAsync(BuiltExecutable, existingProfile, firstRun: true,
            updateRestart, checkMemory: true, cancellationToken);

        logs.Should().Contain("Startup smoke test reached the live Memory page", diagnostics)
            .And.Contain("working slice navigation", diagnostics);
        if (!existingProfile)
            logs.Should().Contain("Showed first-install welcome dialog", diagnostics)
                .And.Contain("Startup smoke test dismissed rendered Welcome dialog", diagnostics);
        else
            logs.Should().NotContain("Showed first-install welcome dialog", diagnostics)
                .And.NotContain("Startup smoke test dismissed rendered Welcome dialog", diagnostics);

        if (updateRestart)
            logs.Should().Contain("Showed What's New dialog for version", diagnostics)
                .And.Contain("Startup smoke test dismissed rendered What's New dialog", diagnostics);
        else
            logs.Should().NotContain("Showed What's New dialog", diagnostics);

        if (existingProfile && !updateRestart)
            logs.Should().Contain("Application started minimized to tray", diagnostics)
                .And.Contain("Startup smoke test reopened the existing window on two consecutive launches", diagnostics);
    }

    // Launch the apphost with its own runtime settings and dependency graph.
    private static string BuiltExecutable => Path.ChangeExtension(typeof(WireBound.Avalonia.App).Assembly.Location,
        OperatingSystem.IsWindows() ? ".exe" : null);

    private static async Task<(string Logs, string Diagnostics)> RunDesktopAsync(string executable, bool existingProfile,
        bool firstRun, bool updateRestart, bool checkMemory, CancellationToken cancellationToken)
    {
        var dataDirectory = Path.Combine(Path.GetTempPath(), $"wirebound-startup-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dataDirectory);
        using var process = new Process();
        var started = false;
        var startupSucceeded = false;
        try
        {
            if (existingProfile)
            {
                var options = new DbContextOptionsBuilder<WireBoundDbContext>()
                    .UseSqlite($"Data Source={Path.Combine(dataDirectory, "wirebound.db")};Pooling=False")
                    .Options;
                await using var context = new WireBoundDbContext(options);
                await context.Database.EnsureCreatedAsync(cancellationToken);
                var settings = await context.Settings.SingleAsync(cancellationToken);
                settings.StartMinimized = true;
                await context.SaveChangesAsync(cancellationToken);
            }

            // A child process keeps Avalonia's singleton dispatcher out of other tests.
            executable = Path.GetFullPath(executable);
            File.Exists(executable).Should().BeTrue($"the smoke test must launch '{executable}'");
            var startInfo = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            startInfo.ArgumentList.Add("--startup-smoke-test");
            startInfo.Environment["WIREBOUND_STARTUP_TEST_DATA_DIRECTORY"] = dataDirectory;
            startInfo.Environment["WIREBOUND_FIRST_RUN"] = firstRun ? "1" : null;
            startInfo.Environment["WIREBOUND_STARTUP_TEST_EXPECT_MINIMIZED"] = existingProfile && !updateRestart ? "1" : "0";
            startInfo.Environment["WIREBOUND_STARTUP_TEST_CHECK_MEMORY"] = checkMemory ? "1" : "0";
            startInfo.Environment["WIREBOUND_UPDATED_TO"] = updateRestart ? "0.13.0" : null;
            process.StartInfo = startInfo;
            started = process.Start();
            started.Should().BeTrue();
            var standardOutput = process.StandardOutput.ReadToEndAsync();
            var standardError = process.StandardError.ReadToEndAsync();

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromSeconds(60));
            try
            {
                await process.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                throw new TimeoutException($"'{executable}' did not finish startup and shutdown within 60 seconds.\n{ReadLogs(dataDirectory)}");
            }

            var logs = ReadLogs(dataDirectory);
            var diagnostics = $"executable: {executable}\nstdout:\n{await standardOutput}\nstderr:\n{await standardError}\nlogs:\n{logs}";
            process.ExitCode.Should().Be(0, diagnostics);
            logs.Should().Contain("Database initialized successfully", diagnostics)
                .And.Contain("Application async initialization completed", diagnostics)
                .And.Contain("Startup smoke test reached a rendered dashboard with active monitoring", diagnostics)
                .And.Contain("Application shutdown complete", diagnostics)
                .And.NotContain("[ERR]", diagnostics)
                .And.NotContain("[FTL]", diagnostics);
            startupSucceeded = true;
            return (logs, diagnostics);
        }
        finally
        {
            if (started && !process.HasExited)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException) when (process.HasExited)
                {
                    // The process exited before it could be stopped.
                }

                await process.WaitForExitAsync();
            }

            try
            {
                Directory.Delete(dataDirectory, recursive: true);
            }
            catch (IOException) when (!startupSucceeded)
            {
                // Preserve startup diagnostics if Windows still holds a test file after the process exits.
            }
        }
    }

    private static string ReadLogs(string dataDirectory)
    {
        var logDirectory = Path.Combine(dataDirectory, "logs");
        if (!Directory.Exists(logDirectory))
            return $"No application logs were created in '{logDirectory}'.";

        return $"{logDirectory}:\n" + string.Join('\n', Directory.GetFiles(logDirectory, "*.log").Select(ReadLog));

        static string ReadLog(string path)
        {
            using var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }
    }
}
