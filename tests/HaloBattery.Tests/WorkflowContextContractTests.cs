using System.Text.RegularExpressions;

namespace HaloBattery.Tests;

public sealed class WorkflowContextContractTests
{
    private static string WorkflowDirectory => Path.Combine(ProviderContractTests.FindRepository(), ".github", "workflows");

    [Fact]
    public void EveryWorkflowUsesOnlyAvailableEnvIfAndPermissionContexts()
    {
        string[] files = Directory.GetFiles(WorkflowDirectory, "*.yml");
        Assert.Equal(6, files.Length);
        foreach (string file in files)
            Assert.True(Problems(File.ReadAllText(file)).Count == 0,
                $"{Path.GetFileName(file)}: {string.Join("; ", Problems(File.ReadAllText(file)))}");
    }

    [Theory]
    [InlineData("env:\n  BAD: ${{ runner.temp }}\n")]
    [InlineData("jobs:\n  build:\n    env:\n      BAD: ${{ runner.temp }}\n")]
    [InlineData("'jobs':\n  'build':\n    'env':\n      BAD: ${{ runner.temp }}\n")]
    [InlineData("env: { BAD: '${{ runner.temp }}' }\n")]
    [InlineData("jobs:\n  build:\n    env:\n      BAD: >-\n        ${{ runner.temp }}\n")]
    [InlineData("env:\n  BAD: |\n    ${{ RuNnEr.temp }}\n")]
    [InlineData("shared: &shared\n  BAD: ${{ runner.temp }}\nenv: *shared\n")]
    [InlineData("jobs: { build: { env: { BAD: '${{ runner.temp }}' } } }\n")]
    public void RunnerInWorkflowOrJobEnvCannotEscapeTheGuard(string yaml) => Assert.NotEmpty(Problems(yaml));

    [Theory]
    [InlineData("jobs:\n  build:\n    steps:\n      - name: Example\n        env:\n          ALLOWED: ${{ runner.temp }}\n        run: echo ok\n")]
    [InlineData("jobs:\n  build:\n    steps:\n      - run: |\n          echo 'env:'\n          echo 'runner.temp is script text'\n")]
    [InlineData("on:\n  push:\n    paths:\n      - 'tools/update_download_badges.ps1'\n      - '.github/workflows/download-badges.yml'\njobs:\n  build:\n    steps:\n      - run: echo ok\n")]
    public void StepEnvAndScriptTextDoNotGetMistakenForWorkflowOrJobEnv(string yaml) => Assert.Empty(Problems(yaml));

    [Theory]
    [InlineData("env:\n  BAD: ${{ env.OTHER }}\n")]
    [InlineData("jobs:\n  build:\n    if: runner.os == 'Windows'\n")]
    [InlineData("jobs:\n  build:\n    steps:\n      - if: secrets.TOKEN != ''\n        run: echo ok\n")]
    [InlineData("permissions:\n  contents: ${{ inputs.permission }}\n")]
    public void OtherUnavailableContextsAndDynamicPermissionsAreRejected(string yaml) => Assert.NotEmpty(Problems(yaml));

    [Theory]
    [InlineData("tests.yml", "tests", "halobattery-validation")]
    [InlineData("unsigned-release.yml", "build", null)]
    [InlineData("release.yml", "build", "halobattery-release-validation")]
    [InlineData("release.yml", "signing_build", "halobattery-release-validation")]
    [InlineData("prerelease.yml", "build", "halobattery-prerelease-validation")]
    public void FirstStepExportsTheOriginalPathsBeforeCheckoutSetupAndRepositoryScripts(string file, string jobName, string? buildRoot)
    {
        Block workflow = Parse(File.ReadAllText(Path.Combine(WorkflowDirectory, file)));
        Block job = workflow.Child("jobs")!.Child(jobName)!;
        Block first = job.Child("steps")!.Children.First();
        Assert.Equal("pwsh", first.Child("shell")?.Value ?? job.Child("defaults")?.Child("run")?.Child("shell")?.Value);
        Assert.Null(first.Child("uses"));
        string script = first.Child("run")!.Value;
        Assert.Contains("\"DOTNET_INSTALL_DIR=$(Join-Path $env:RUNNER_TEMP 'dotnet-10')\" >> $env:GITHUB_ENV", script);
        Assert.Contains("\"NUGET_PACKAGES=$(Join-Path $env:RUNNER_TEMP 'nuget/packages')\" >> $env:GITHUB_ENV", script);
        if (buildRoot is not null)
            Assert.Contains($"\"HALOBATTERY_BUILD_ROOT=$(Join-Path $env:RUNNER_TEMP '{buildRoot}')\" >> $env:GITHUB_ENV", script);
        else
        {
            Assert.DoesNotContain("HALOBATTERY_BUILD_ROOT=", script);
            Assert.True(script.IndexOf("$env:CONFIRM_UNSIGNED -cne 'UNSIGNED-RELEASE'", StringComparison.Ordinal) <
                script.IndexOf("DOTNET_INSTALL_DIR=", StringComparison.Ordinal));
            Assert.True(script.IndexOf("$env:GITHUB_SHA -cnotmatch", StringComparison.Ordinal) <
                script.IndexOf("DOTNET_INSTALL_DIR=", StringComparison.Ordinal));
        }
        Assert.DoesNotContain("./scripts/", script);
        Assert.DoesNotContain("dotnet ", script);
    }

    [Theory]
    [InlineData("payload", "payload-inno")]
    [InlineData("internal", "internal")]
    [InlineData("installer", "installer")]
    public void ProductionApprovalHasTimeForManualReviewAndDownload(string stage, string configuration)
    {
        Block jobs = Parse(File.ReadAllText(Path.Combine(WorkflowDirectory, "release.yml"))).Child("jobs")!;
        foreach (string mode in new[] { "test", "release" })
        {
            bool production = mode == "release";
            Block job = jobs.Child($"{mode}_sign_{stage}")!;
            Assert.Equal($"signpath-{mode}", job.Child("environment")?.Value);
            Assert.Equal(production ? "75" : "30", job.Child("timeout-minutes")?.Value);
            Block sign = job.Child("steps")!.Children.Single(step => step.Child("id")?.Value == "sign");
            Block inputs = sign.Child("with")!;
            Assert.Equal($"{mode}-signing", inputs.Child("signing-policy-slug")?.Value);
            Assert.Equal($"{configuration}-{mode}", inputs.Child("artifact-configuration-slug")?.Value);
            Assert.Equal("true", inputs.Child("wait-for-completion")?.Value);
            Assert.Equal(production ? "3600" : null, inputs.Child("wait-for-completion-timeout-in-seconds")?.Value);
        }
    }

    [Theory]
    [InlineData("release.yml", "signing_verify", "release_assets", " -Preview:($env:SIGNING_MODE -ceq 'Test')")]
    [InlineData("unsigned-release.yml", "build", "assets", "")]
    [InlineData("prerelease.yml", "build", "publish_assets", " -Preview")]
    public void PublicationRequiresPreviousStableUpgradeBeforeUpload(
        string file, string jobName, string artifactStep, string mode)
    {
        Block jobs = Parse(File.ReadAllText(Path.Combine(WorkflowDirectory, file))).Child("jobs")!;
        Block job = jobs.Child(jobName)!;
        Assert.Equal("read", job.Child("permissions")!.Child("contents")!.Value);
        Assert.Null(job.Child("continue-on-error"));
        var steps = job.Child("steps")!.Children;
        var gate = Assert.Single(steps, step => step.Child("run")?.Value.StartsWith(
            "./scripts/verify_previous_update.ps1 ", StringComparison.Ordinal) == true);
        Assert.Equal("./scripts/verify_previous_update.ps1 -AssetsDirectory release-assets" + mode,
            gate.Child("run")!.Value);
        Assert.Null(gate.Child("if"));
        Assert.Null(gate.Child("continue-on-error"));
        var upload = Assert.Single(steps, step => step.Child("id")?.Value == artifactStep);
        Assert.True(gate.Line < upload.Line);
        Assert.Equal("release-assets/", upload.Child("with")!.Child("path")!.Value);
        Assert.Equal("${{ steps." + artifactStep + ".outputs.artifact-id }}",
            job.Child("outputs")!.Child("release-artifact")!.Value);

        Block publish = jobs.Child("publish")!;
        Assert.Equal(jobName, publish.Child("needs")!.Value);
        string condition = publish.Child("if")!.Value;
        if (condition.Contains("always()", StringComparison.Ordinal))
            Assert.Contains($"needs.{jobName}.result == 'success'", condition);
        var download = publish.Child("steps")!.Children.First();
        Assert.Equal("${{ needs." + jobName + ".outputs.release-artifact }}",
            download.Child("with")!.Child("artifact-ids")!.Value);
    }

    [Theory]
    [InlineData("test")]
    [InlineData("release")]
    public void SigningPayloadSelectsOnlyTheNativeApplicationAndInnoHelper(string mode)
    {
        string directory = Path.Combine(ProviderContractTests.FindRepository(), ".github", "signpath");
        var xml = System.Xml.Linq.XDocument.Load(Path.Combine(directory, $"payload-inno-{mode}.xml"));
        System.Xml.Linq.XNamespace ns = "http://signpath.io/artifact-configuration/v1";
        var files = xml.Root!.Element(ns + "zip-file")!.Elements().ToArray();
        Assert.Equal(new[] { "HaloBattery.exe", "inno-helper-amd64.exe" },
            files.Select(file => file.Attribute("path")!.Value));
        Assert.All(files, file =>
        {
            Assert.Equal(ns + "pe-file", file.Name);
            Assert.Equal("sha256", file.Element(ns + "authenticode-sign")?.Attribute("hash-algorithm")?.Value);
        });
    }

    // Parse the block-mapping/sequence structure used by these workflows, not
    // regex indentation ranges that could mistake PowerShell/YAML in run: for
    // workflow keys. Full YAML syntax is independently validated by the build
    // audit. Unsupported flow jobs/env and aliases fail closed in this guard.
    private sealed class Block(string key, int indent, int line, string value)
    {
        public string Key { get; } = key;
        public int Indent { get; } = indent;
        public int Line { get; } = line;
        public string Value { get; set; } = value;
        public List<Block> Children { get; } = [];
        public Block? Child(string name) => Children.SingleOrDefault(n => n.Key == name);
        public IEnumerable<Block> Descendants() => Children.SelectMany(n => new[] { n }.Concat(n.Descendants()));
    }

    private static Block Parse(string yaml)
    {
        var root = new Block("$root", -1, 0, "");
        var stack = new Stack<Block>();
        stack.Push(root);
        Block? scalar = null;
        string[] lines = yaml.Replace("\r\n", "\n").Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i], trimmed = line.TrimStart(' ');
            if (string.IsNullOrWhiteSpace(line) || trimmed.StartsWith('#')) continue;
            int indent = line.Length - trimmed.Length;
            if (scalar is not null && indent > scalar.Indent)
            {
                scalar.Value += trimmed + "\n";
                continue;
            }
            scalar = null;
            if (trimmed is "---" or "...") throw new FormatException("Multiple YAML documents are not workflow mappings.");
            while (stack.Peek().Indent >= indent) stack.Pop();
            bool sequence = trimmed.StartsWith("- ", StringComparison.Ordinal);
            if (sequence)
            {
                var item = new Block("$item", indent, i + 1, "");
                stack.Peek().Children.Add(item);
                stack.Push(item);
                trimmed = trimmed[2..];
                indent += 2;
            }
            Match match = Regex.Match(trimmed, "^(?<key>[A-Za-z0-9_.-]+|\"[^\"]+\"|'[^']+'|<<):(?:\\s+(?<value>.*)|$)");
            if (!match.Success)
            {
                if (!sequence) throw new FormatException($"Unsupported workflow mapping at line {i + 1}.");
                stack.Peek().Value = trimmed;
                continue;
            }
            string key = match.Groups["key"].Value.Trim('\'', '"');
            string value = match.Groups["value"].Value;
            var block = new Block(key, indent, i + 1, value);
            if (stack.Peek().Children.Any(n => n.Key == key)) throw new FormatException($"Duplicate workflow key at line {i + 1}.");
            stack.Peek().Children.Add(block);
            stack.Push(block);
            if (Regex.IsMatch(value, @"^[|>][0-9+-]*(?:\s+#.*)?$"))
            {
                block.Value = "";
                scalar = block;
            }
        }
        return root;
    }

    private static IReadOnlyList<string> Problems(string yaml)
    {
        var errors = new List<string>();
        Block root;
        try { root = Parse(yaml); }
        catch (FormatException error) { return [error.Message]; }
        void CheckValue(Block node, string path, string allowed, bool condition = false)
        {
            string[] expressions = condition && !node.Value.Contains("${{", StringComparison.Ordinal)
                ? [node.Value]
                : Regex.Matches(node.Value, @"\$\{\{([\s\S]*?)\}\}").Select(m => m.Groups[1].Value).ToArray();
            foreach (string expression in expressions)
            {
                string code = Regex.Replace(expression, @"'(?:[^']|'')*'", "''");
                foreach (Match reference in Regex.Matches(code, @"(?<![\w.\]])\b([A-Za-z_][A-Za-z0-9_]*)\s*(?=[.\[])", RegexOptions.IgnoreCase))
                    if (!allowed.Split(' ').Contains(reference.Groups[1].Value, StringComparer.OrdinalIgnoreCase))
                        errors.Add($"{path}:{node.Line}: unavailable context {reference.Groups[1].Value}");
                if (condition && path.EndsWith(".if", StringComparison.Ordinal) && !path.Contains(".steps.", StringComparison.Ordinal) &&
                    Regex.IsMatch(code, @"\bhashFiles\s*\(", RegexOptions.IgnoreCase))
                    errors.Add($"{path}:{node.Line}: hashFiles is unavailable before a runner starts");
            }
        }
        void CheckEnv(Block? env, string path, string allowed, bool prohibitRunner)
        {
            if (env is null) return;
            if (env.Value.Length != 0 || env.Children.Any(n => n.Key == "<<"))
                errors.Add($"{path}:{env.Line}: use an explicit block mapping, not flow/alias/merge env");
            foreach (Block node in new[] { env }.Concat(env.Descendants()))
            {
                if (prohibitRunner && Regex.IsMatch(node.Value, @"\brunner\s*\.", RegexOptions.IgnoreCase))
                    errors.Add($"{path}:{node.Line}: runner is unavailable before a runner starts");
                CheckValue(node, path, allowed);
            }
        }
        void CheckPermissions(Block? permissions, string path)
        {
            if (permissions is null) return;
            if (permissions.Value.Length != 0 && permissions.Value is not ("read-all" or "write-all" or "{}"))
                errors.Add($"{path}:{permissions.Line}: permission scope must be literal");
            foreach (Block node in permissions.Descendants())
                if (node.Value.Trim('\'', '"') is not ("read" or "write" or "none"))
                    errors.Add($"{path}:{node.Line}: permission levels must be literal");
        }
        CheckEnv(root.Child("env"), "env", "github secrets inputs vars", true);
        CheckPermissions(root.Child("permissions"), "permissions");
        Block? jobs = root.Child("jobs");
        if (jobs?.Value.Length > 0) errors.Add("jobs must be an explicit block mapping for context validation");
        foreach (Block job in jobs?.Children ?? [])
        {
            string path = "jobs." + job.Key;
            CheckEnv(job.Child("env"), path + ".env", "github needs strategy matrix vars secrets inputs", true);
            CheckPermissions(job.Child("permissions"), path + ".permissions");
            if (job.Child("if") is { } jobIf) CheckValue(jobIf, path + ".if", "github needs vars inputs", true);
            foreach (Block step in job.Child("steps")?.Children ?? [])
            {
                CheckEnv(step.Child("env"), path + ".steps.env", "github needs strategy matrix job runner env vars secrets steps inputs", false);
                if (step.Child("if") is { } stepIf)
                    CheckValue(stepIf, path + ".steps.if", "github needs strategy matrix job runner env vars steps inputs", true);
            }
        }
        return errors;
    }
}
