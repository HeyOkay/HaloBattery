using System.Diagnostics;

namespace HaloBattery.Tests;

public sealed class PublishScriptSafetyTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RealPublicationPromotionPreservesPortableDataOnSuccessAndFailure(bool stageExists)
    {
        string fixture = Path.Combine(Path.GetTempPath(), "halo-publish-safety-" + Guid.NewGuid().ToString("N"));
        string output = Path.Combine(fixture, "publish");
        string stage = Path.Combine(fixture, "publish.stage-fixture");
        string backup = Path.Combine(fixture, "publish.backup-fixture");
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "HaloBattery.exe"), "previous application fixture");
        File.WriteAllText(Path.Combine(output, "config.json"), "portable configuration sentinel");
        Directory.CreateDirectory(Path.Combine(output, "profiles"));
        File.WriteAllText(Path.Combine(output, "profiles", "history.json"), "unique portable history sentinel");
        if (stageExists)
        {
            Directory.CreateDirectory(stage);
            File.WriteAllText(Path.Combine(stage, "HaloBattery.exe"), "new application fixture");
        }

        try
        {
            string harness = Path.Combine(fixture, "promotion-fixture.ps1");
            File.WriteAllText(harness, """
                $ErrorActionPreference = 'Stop'
                Set-StrictMode -Version Latest
                $sourcePath = $args[0]
                $outputParent = $args[1]
                $source = [IO.File]::ReadAllText($sourcePath)
                $tokens = $null; $parseErrors = $null
                $ast = [System.Management.Automation.Language.Parser]::ParseInput($source, [ref]$tokens, [ref]$parseErrors)
                if ($parseErrors.Count) { throw 'Publisher source has PowerShell parse errors.' }
                foreach ($name in @('Assert-NoReparsePoint', 'Remove-OwnedPublishDirectory')) {
                    $definitions = @($ast.FindAll({ param($node)
                        $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -ceq $name
                    }, $true))
                    if ($definitions.Count -ne 1) { throw "Expected one real function: $name" }
                    . ([scriptblock]::Create($definitions[0].Extent.Text))
                }
                # Execute the real production promotion, including its real removal
                # function if called. No filesystem commands are mocked or replaced.
                $start = $source.IndexOf('    $previousMoved = $false', [StringComparison]::Ordinal)
                $end = $source.IndexOf('    Write-Host "HaloBattery single executable published to ', $start, [StringComparison]::Ordinal)
                if ($start -lt 0 -or $end -lt $start) { throw 'Production promotion block not found.' }
                $end = $source.IndexOf("`n", $end)
                if ($end -lt 0) { throw 'Publication status boundary not found.' }
                $outputName = 'publish'
                $OutputDirectory = Join-Path $outputParent $outputName
                $stageDirectory = Join-Path $outputParent 'publish.stage-fixture'
                $backupDirectory = Join-Path $outputParent 'publish.backup-fixture'
                $stageCreated = $true
                $contained = 'true'; $aot = 'true'
                . ([scriptblock]::Create($source.Substring($start, $end - $start)))
                """ + Environment.NewLine);
            var start = new ProcessStartInfo("pwsh")
            {
                UseShellExecute = false, CreateNoWindow = true,
                RedirectStandardOutput = true, RedirectStandardError = true
            };
            foreach (string value in new[]
            {
                "-NoProfile", "-NonInteractive", "-File", harness,
                Path.Combine(ProviderContractTests.FindRepository(), "scripts", "build_settings.ps1"), fixture
            }) start.ArgumentList.Add(value);
            using var process = Process.Start(start)!;
            Task<string> stdout = process.StandardOutput.ReadToEndAsync();
            Task<string> stderr = process.StandardError.ReadToEndAsync();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await process.WaitForExitAsync(timeout.Token);
            string diagnostics = await stdout + await stderr;

            if (stageExists)
            {
                Assert.True(process.ExitCode == 0, diagnostics);
                Assert.Equal("new application fixture", File.ReadAllText(Path.Combine(output, "HaloBattery.exe")));
                Assert.False(Directory.Exists(stage));
                Assert.Equal("previous application fixture", File.ReadAllText(Path.Combine(backup, "HaloBattery.exe")));
                AssertPortableData(backup);
                Assert.False(File.Exists(Path.Combine(output, "config.json")));
            }
            else
            {
                Assert.NotEqual(0, process.ExitCode);
                Assert.Equal("previous application fixture", File.ReadAllText(Path.Combine(output, "HaloBattery.exe")));
                AssertPortableData(output);
                Assert.False(Directory.Exists(backup));
            }
        }
        finally { Directory.Delete(fixture, recursive: true); }
    }

    private static void AssertPortableData(string directory)
    {
        Assert.Equal("portable configuration sentinel", File.ReadAllText(Path.Combine(directory, "config.json")));
        Assert.Equal("unique portable history sentinel", File.ReadAllText(Path.Combine(directory, "profiles", "history.json")));
    }
}
