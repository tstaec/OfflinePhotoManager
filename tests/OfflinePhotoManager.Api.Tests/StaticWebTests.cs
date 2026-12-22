using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace OfflinePhotoManager.Api.Tests;

[Collection(EnvironmentVariableTestCollection.Name)]
public sealed class StaticWebTests
{
    [Fact]
    public async Task ServesFrontendEntryPointAndAssetsFromWebRoot()
    {
        var temporaryRoot = Directory.CreateTempSubdirectory("offline-photo-manager-web-");
        var webRoot = Directory.CreateDirectory(Path.Combine(temporaryRoot.FullName, "wwwroot"));
        var originalXdgDataHome = Environment.GetEnvironmentVariable("XDG_DATA_HOME");

        try
        {
            await File.WriteAllTextAsync(
                Path.Combine(webRoot.FullName, "index.html"),
                "<!doctype html><app-root></app-root>");
            await File.WriteAllTextAsync(Path.Combine(webRoot.FullName, "main.js"), "static asset");
            Environment.SetEnvironmentVariable(
                "XDG_DATA_HOME",
                Path.Combine(temporaryRoot.FullName, "data"));

            using var factory = new WebApplicationFactory<Program>()
                .WithWebHostBuilder(builder => builder.UseWebRoot(webRoot.FullName));
            using var client = factory.CreateClient();

            var page = await client.GetAsync("/");
            Assert.Equal(HttpStatusCode.OK, page.StatusCode);
            Assert.Equal(
                "<!doctype html><app-root></app-root>",
                await page.Content.ReadAsStringAsync());

            var asset = await client.GetAsync("/main.js");
            Assert.Equal(HttpStatusCode.OK, asset.StatusCode);
            Assert.Equal("static asset", await asset.Content.ReadAsStringAsync());
        }
        finally
        {
            Environment.SetEnvironmentVariable("XDG_DATA_HOME", originalXdgDataHome);
            Directory.Delete(temporaryRoot.FullName, recursive: true);
        }
    }
}
