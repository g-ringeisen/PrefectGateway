using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WurthFrance.PrefectGateway.Infrastructure.Configuration;
using WurthFrance.PrefectGateway.Infrastructure.Uploads;

namespace WurthFrance.PrefectGateway.UnitTests.Infrastructure;

public sealed class UploadStorageTests : IDisposable
{
    private static readonly Guid Deployment = Guid.NewGuid();
    private readonly string root = Path.Combine(Path.GetTempPath(), "pgw-uploads-" + Guid.NewGuid().ToString("N"));
    private readonly ManualTime time = new(new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero));
    private readonly GatewayOptions options;
    private readonly UploadStorage storage;

    public UploadStorageTests()
    {
        options = new GatewayOptions
        {
            Workspaces =
            {
                ["prod"] = new WorkspaceOptions
                {
                    ApiUrl = "http://prefect:4200/api",
                    Uploads = new UploadOptions
                    {
                        StorageRoot = root,
                        FlowRoot = "/mnt/uploads/prod/",
                        BaseUrl = "https://files.example/prod/",
                        MaxSizeMb = 1,
                        RetentionDays = 10,
                    },
                },
                ["other"] = new WorkspaceOptions { ApiUrl = "http://prefect:4200/api" },
            },
        };
        storage = new UploadStorage(new StaticOptionsMonitor(options), time, NullLogger<UploadStorage>.Instance);
    }

    public void Dispose()
    {
        if (Directory.Exists(root))
            Directory.Delete(root, recursive: true);
    }

    private Task<UploadedFile> SaveAsync(string name = "data.csv", int size = 10, long maxBytes = 1024 * 1024) =>
        storage.SaveAsync("alice", "prod", Deployment, "fichier", name, new MemoryStream(new byte[size]), maxBytes, CancellationToken.None);

    private string PhysicalPath(UploadedFile file) => Path.Combine(root, file.RelativePath.Replace('/', Path.DirectorySeparatorChar));

    [Fact]
    public void Settings_reflect_the_workspace_configuration()
    {
        var settings = storage.GetSettings("prod")!;
        Assert.Equal(1024 * 1024, settings.MaxBytes);
        Assert.True(settings.Supports(UploadTarget.Path));
        Assert.True(settings.Supports(UploadTarget.Url));
        Assert.Null(storage.GetSettings("other"));
        Assert.Null(storage.GetSettings("missing"));
    }

    [Fact]
    public async Task Saved_file_is_written_under_a_dated_unique_folder()
    {
        var file = await SaveAsync(size: 42);

        Assert.Equal(42, file.Size);
        Assert.Equal("data.csv", file.FileName);
        Assert.Equal($"2026-12-19/{file.Id:N}/data.csv", file.RelativePath);
        Assert.Equal(42, new FileInfo(PhysicalPath(file)).Length);
    }

    [Fact]
    public async Task Resolve_gives_the_path_seen_by_the_worker_or_the_url()
    {
        var file = await SaveAsync("rapport été.csv");

        Assert.Equal($"/mnt/uploads/prod/2026-12-19/{file.Id:N}/rapport été.csv",
            storage.Resolve(file.Id, "alice", "prod", Deployment, "fichier", UploadTarget.Path));
        Assert.Equal($"https://files.example/prod/2026-12-19/{file.Id:N}/rapport%20%C3%A9t%C3%A9.csv",
            storage.Resolve(file.Id, "alice", "prod", Deployment, "fichier", UploadTarget.Url));
    }

    [Fact]
    public async Task Resolve_refuses_another_user_deployment_or_parameter()
    {
        var file = await SaveAsync();

        Assert.Null(storage.Resolve(file.Id, "bob", "prod", Deployment, "fichier", UploadTarget.Path));
        Assert.Null(storage.Resolve(file.Id, "alice", "prod", Guid.NewGuid(), "fichier", UploadTarget.Path));
        Assert.Null(storage.Resolve(file.Id, "alice", "prod", Deployment, "autre", UploadTarget.Path));
        Assert.Null(storage.Resolve(Guid.NewGuid(), "alice", "prod", Deployment, "fichier", UploadTarget.Path));
    }

    [Fact]
    public async Task Too_large_file_is_rejected_and_nothing_is_kept()
    {
        await Assert.ThrowsAsync<UploadTooLargeException>(() => SaveAsync(size: 200_000, maxBytes: 100_000));

        Assert.Empty(Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Discard_deletes_a_pending_file_of_the_same_user_only()
    {
        var file = await SaveAsync();

        storage.Discard(file.Id, "bob");
        Assert.True(File.Exists(PhysicalPath(file)));

        storage.Discard(file.Id, "alice");
        Assert.False(Directory.Exists(Path.GetDirectoryName(PhysicalPath(file))));
        Assert.Null(storage.Resolve(file.Id, "alice", "prod", Deployment, "fichier", UploadTarget.Path));
    }

    [Fact]
    public async Task Committed_file_is_no_longer_discarded()
    {
        var file = await SaveAsync();

        storage.Commit(file.Id);
        storage.Discard(file.Id, "alice");

        Assert.True(File.Exists(PhysicalPath(file)));
    }

    [Fact]
    public async Task Cleanup_removes_abandoned_files_and_expired_folders_only()
    {
        var launched = await SaveAsync("launched.csv");
        storage.Commit(launched.Id);
        var abandoned = await SaveAsync("abandoned.csv");
        var old = Directory.CreateDirectory(Path.Combine(root, "2026-12-01", "x")).Parent!.FullName;
        var unrelated = Directory.CreateDirectory(Path.Combine(root, "à-garder")).FullName;

        time.Now += UploadStorage.PendingLifetime + TimeSpan.FromMinutes(1);
        storage.Cleanup();

        Assert.True(File.Exists(PhysicalPath(launched)));
        Assert.False(File.Exists(PhysicalPath(abandoned)));
        Assert.False(Directory.Exists(old)); // 2026-12-01 < 2026-12-20 - 10 jours
        Assert.True(Directory.Exists(unrelated));
    }

    [Theory]
    [InlineData("data.csv", "data.csv")]
    [InlineData(@"C:\Users\alice\data.csv", "data.csv")]
    [InlineData("../../etc/passwd", "passwd")]
    [InlineData("a:b*c?.txt", "a_b_c_.txt")]
    [InlineData("rapport. ", "rapport")]
    [InlineData("CON.txt", "_CON.txt")]
    [InlineData("...", "fichier")]
    [InlineData("", "fichier")]
    public void File_names_are_made_safe(string input, string expected) =>
        Assert.Equal(expected, UploadStorage.SanitizeFileName(input));

    [Fact]
    public void Long_file_names_keep_their_extension()
    {
        var name = UploadStorage.SanitizeFileName(new string('a', 300) + ".xlsx");
        Assert.Equal(120, name.Length);
        Assert.EndsWith(".xlsx", name);
    }

    [Theory]
    [InlineData("/mnt/uploads", "/mnt/uploads/2026-12-19/abc/data.csv")]
    [InlineData("/mnt/uploads/", "/mnt/uploads/2026-12-19/abc/data.csv")]
    [InlineData(@"\\srv\share\prod", @"\\srv\share\prod\2026-12-19\abc\data.csv")]
    [InlineData(@"D:\uploads\", @"D:\uploads\2026-12-19\abc\data.csv")]
    public void Flow_path_uses_the_separator_of_the_flow_root(string flowRoot, string expected) =>
        Assert.Equal(expected, UploadStorage.ToFlowPath(flowRoot, "2026-12-19/abc/data.csv"));

    [Fact]
    public void Validator_checks_the_upload_configuration()
    {
        options.Workspaces["prod"].Uploads = new UploadOptions { StorageRoot = "relative", BaseUrl = "ftp://x", MaxSizeMb = 0 };

        var result = new GatewayOptionsValidator().Validate(null, options);

        Assert.True(result.Failed);
        Assert.Contains(result.Failures!, f => f.Contains("StorageRoot"));
        Assert.Contains(result.Failures!, f => f.Contains("BaseUrl"));
        Assert.Contains(result.Failures!, f => f.Contains("MaxSizeMb"));
    }

    [Fact]
    public void Validator_requires_a_flow_root_or_a_base_url()
    {
        options.Workspaces["prod"].Uploads = new UploadOptions { StorageRoot = root };

        var result = new GatewayOptionsValidator().Validate(null, options);

        Assert.Contains(result.Failures!, f => f.Contains("FlowRoot"));
    }

    private sealed class ManualTime(DateTimeOffset now) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = now;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class StaticOptionsMonitor(GatewayOptions value) : IOptionsMonitor<GatewayOptions>
    {
        public GatewayOptions CurrentValue => value;
        public GatewayOptions Get(string? name) => value;
        public IDisposable? OnChange(Action<GatewayOptions, string?> listener) => null;
    }
}
