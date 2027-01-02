using System.Text.Json;
using Xunit;
using SourceGit.AI;

namespace SourceGit.Tests
{
    [Trait("Category", "Unit")]
    public class ApiKeyTests
    {
        [Fact]
        public void GetRawApiKey_ResolvesEnvironmentAtReadTimeAndPreservesLiteralPlainText()
        {
            var variable = $"SOURCEGIT_TEST_APIKEY_{Guid.NewGuid():N}";
            var previous = Environment.GetEnvironmentVariable(variable);
            try
            {
                var key = new ApiKey { Storage = ApiKeyStorage.EnvironmentVariable, KeyToAccess = variable };
                Environment.SetEnvironmentVariable(variable, "fixture-first");
                Assert.Equal("fixture-first", key.GetRawApiKey());
                Environment.SetEnvironmentVariable(variable, "fixture-second");
                Assert.Equal("fixture-second", key.GetRawApiKey());
                Environment.SetEnvironmentVariable(variable, null);
                Assert.Null(key.GetRawApiKey());

                key.Storage = ApiKeyStorage.PlainText;
                Assert.Equal(variable, key.GetRawApiKey());
            }
            finally
            {
                Environment.SetEnvironmentVariable(variable, previous);
            }
        }

        [Fact]
        public void AddOrUpdate_UpdatesOneServiceAndPersistsRemovalWithoutAffectingAnother()
        {
            var first = $"https://first-{Guid.NewGuid():N}.invalid/";
            var second = $"https://second-{Guid.NewGuid():N}.invalid/";
            var configFile = Path.Combine(Native.OS.BasicDirectories.ConfigDir, "api_keys.json");
            try
            {
                ApiKeyManager.AddOrUpdate(new ApiKey { Service = first, Storage = ApiKeyStorage.PlainText, KeyToAccess = "fixture-old" });
                ApiKeyManager.AddOrUpdate(new ApiKey { Service = second, Storage = ApiKeyStorage.PlainText, KeyToAccess = "fixture-other" });
                ApiKeyManager.AddOrUpdate(new ApiKey { Service = first, Storage = ApiKeyStorage.EnvironmentVariable, KeyToAccess = "SOURCEGIT_TEST_FAKE_KEY" });
                ApiKeyManager.AddOrUpdate(new ApiKey { Service = first, Storage = ApiKeyStorage.EnvironmentVariable, KeyToAccess = "SOURCEGIT_TEST_FAKE_KEY" });

                var saved = JsonSerializer.Deserialize<List<ApiKey>>(File.ReadAllText(configFile))!;
                Assert.Multiple(
                    () => Assert.Equal(1, saved.Count(key => key.Service == first)),
                    () => Assert.Equal(ApiKeyStorage.EnvironmentVariable, saved.Single(key => key.Service == first).Storage),
                    () => Assert.Equal("SOURCEGIT_TEST_FAKE_KEY", saved.Single(key => key.Service == first).KeyToAccess),
                    () => Assert.Equal("SOURCEGIT_TEST_FAKE_KEY", ApiKeyManager.Get(first).KeyToAccess),
                    () => Assert.Null(ApiKeyManager.Get(first.ToUpperInvariant())),
                    () => Assert.True(new Service { Server = first }.HasValidApiKey),
                    () => Assert.False(File.Exists(configFile + ".tmp")));

                ApiKeyManager.Remove(first);
                ApiKeyManager.Remove(first);
                saved = JsonSerializer.Deserialize<List<ApiKey>>(File.ReadAllText(configFile))!;
                Assert.Multiple(
                    () => Assert.DoesNotContain(saved, key => key.Service == first),
                    () => Assert.Equal("fixture-other", saved.Single(key => key.Service == second).KeyToAccess),
                    () => Assert.Null(ApiKeyManager.Get(first)),
                    () => Assert.Equal("fixture-other", ApiKeyManager.Get(second).GetRawApiKey()),
                    () => Assert.False(new Service { Server = first }.HasValidApiKey));
            }
            finally
            {
                ApiKeyManager.Remove(first);
                ApiKeyManager.Remove(second);
            }
        }
    }
}
