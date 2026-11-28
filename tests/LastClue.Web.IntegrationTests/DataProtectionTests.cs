using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;

namespace LastClue.Web.IntegrationTests;

public sealed class DataProtectionTests
{
    [Fact]
    public void Configured_keys_path_persists_keys_that_a_restarted_host_can_read()
    {
        var keysPath = Path.Combine(Path.GetTempPath(), "lastclue-keys-" + Guid.NewGuid().ToString("N"));
        try
        {
            string protectedValue;
            using (var first = CreateFactory(keysPath))
            {
                protectedValue = first.Services.GetRequiredService<IDataProtectionProvider>()
                    .CreateProtector("test").Protect("sign-in");
            }

            Assert.NotEmpty(Directory.GetFiles(keysPath, "key-*.xml"));

            // A new host with the same folder stands in for an App Service restart.
            using var second = CreateFactory(keysPath);
            Assert.Equal("sign-in", second.Services.GetRequiredService<IDataProtectionProvider>()
                .CreateProtector("test").Unprotect(protectedValue));
        }
        finally
        {
            if (Directory.Exists(keysPath))
                Directory.Delete(keysPath, recursive: true);
        }
    }

    // UseSetting applies before Program reads the key path, like an App Service setting does.
    private static WebApplicationFactory<Program> CreateFactory(string keysPath) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
            builder.UseSetting("DataProtection:KeysPath", keysPath));
}
