using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace GameTrack.Tests.Fakes;

/// <summary>Минимальное окружение хоста для тестов cookie (Secure зависит от окружения).</summary>
public sealed class TestHostEnvironment : IHostEnvironment
{
    public TestHostEnvironment(string environmentName = "Development")
    {
        EnvironmentName = environmentName;
    }

    public string EnvironmentName { get; set; }

    public string ApplicationName { get; set; } = "GameTrack.Api";

    public string ContentRootPath { get; set; } = AppContext.BaseDirectory;

    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}
