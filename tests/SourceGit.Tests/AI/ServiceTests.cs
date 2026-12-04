using System.Text.Json;
using Xunit;
using SourceGit.AI;

namespace SourceGit.Tests
{
    [Trait("Category", "Unit")]
    public class ServiceTests
    {
        [Fact]
        public void ModelSelection_TracksManualModelAndInvalidatesCacheWhenModeChanges()
        {
            var service = new Service { CachedAvailableModels = ["discovered-a", "discovered-b"] };
            service.Model = "chosen";
            Assert.Equal(new[] { "discovered-a", "discovered-b" }, service.CachedAvailableModels);

            service.AutoFetchAvailableModels = false;
            Assert.Equal(new[] { "chosen" }, service.CachedAvailableModels);
            service.Model = "replacement";
            Assert.Equal(new[] { "replacement" }, service.CachedAvailableModels);
            service.Model = string.Empty;
            Assert.Empty(service.CachedAvailableModels);
            service.Model = "manual";
            service.AutoFetchAvailableModels = true;
            Assert.Empty(service.CachedAvailableModels);
        }

        [Fact]
        public void Serialize_PersistsServiceSettingsButExcludesCachedSecretsAndModelResults()
        {
            var service = new Service
            {
                Name = "Fixture service",
                Server = "https://example.invalid/v1/",
                Model = "fixture-model",
                AdditionalPrompt = "Use a concise subject",
                ExtraHeaders = "X-Fixture: value",
                AutoFetchAvailableModels = false,
                CachedApiKey = "fixture-only-secret",
                CachedAvailableModels = ["transient-result"],
            };

            var serialized = JsonSerializer.Serialize(service);
            using var doc = JsonDocument.Parse(serialized);
            var roundTrip = JsonSerializer.Deserialize<Service>(serialized)!;

            Assert.Multiple(
                () => Assert.False(doc.RootElement.TryGetProperty(nameof(Service.CachedApiKey), out _)),
                () => Assert.False(doc.RootElement.TryGetProperty(nameof(Service.CachedAvailableModels), out _)),
                () => Assert.False(doc.RootElement.TryGetProperty(nameof(Service.HasValidApiKey), out _)),
                () => Assert.DoesNotContain("fixture-only-secret", serialized),
                () => Assert.DoesNotContain("transient-result", serialized),
                () => Assert.Equal(service.Name, roundTrip.Name),
                () => Assert.Equal(service.Server, roundTrip.Server),
                () => Assert.Equal(service.Model, roundTrip.Model),
                () => Assert.Equal(service.AdditionalPrompt, roundTrip.AdditionalPrompt),
                () => Assert.Equal(service.ExtraHeaders, roundTrip.ExtraHeaders),
                () => Assert.False(roundTrip.AutoFetchAvailableModels),
                () => Assert.Empty(roundTrip.CachedApiKey));
        }
    }
}
