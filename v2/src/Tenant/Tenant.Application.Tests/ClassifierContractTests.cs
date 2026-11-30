using System.Net;
using System.Text;
using Tenant.Domain.Configuration;
using Tenant.Domain.Entities;
using Tenant.Infrastructure.Ai;

namespace Tenant.Application.Tests;

public class ClassifierContractTests
{
    private sealed class Settings : IClassificationSettings
    {
        public string BaseUrl => "http://classifier.test/";
        public bool IncludeTags => true;
    }

    private sealed class Reply(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("/classify?tags=true", request.RequestUri!.PathAndQuery);
            Assert.IsType<MultipartFormDataContent>(request.Content);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }

    private static async Task<RecordingPartAnalysis> Store(string json)
    {
        var settings = new Settings();
        using var client = new HttpClient(new Reply(json)) { BaseAddress = new Uri(settings.BaseUrl) };
        var result = await new AiModelDialectClassifier(client, settings).ClassifyAsync([], "part.wav");
        var analysis = new RecordingPartAnalysis();
        analysis.SetResult(result);
        return analysis;
    }

    [Fact]
    public async Task LegacyResponseKeepsLabelAndAbsentFields()
    {
        var analysis = await Store("""{"representantId":0,"segments":[{"interval":[0,3],"label":"BC","isRepresentant":true,"fullPredictions":{}}]}""");
        Assert.False(analysis.HasModelMetadata);
        var segment = Assert.Single(analysis.ReadResult().Segments);
        Assert.Equal("BC", segment.Label);
        Assert.True(segment.IsRepresentant);
        Assert.Null(segment.Confidence);
        Assert.Null(segment.Elements);
    }

    [Fact]
    public async Task OnnxEmptyDetectionIsAStoredResult()
    {
        var analysis = await Store("""{"model":{"labels":["BC"],"outputs":["probs"]},"duration":4,"segments":[],"representantId":-1}""");
        Assert.True(analysis.HasModelMetadata);
        Assert.Empty(analysis.ReadResult().Segments);
    }

    [Fact]
    public async Task OnnxOptionalOutputsSurviveStorageInNativeUnits()
    {
        var analysis = await Store("""
            {"model":{"labels":["BC"],"outputs":["probs"],"frameSeconds":0.04},"duration":4,"representantId":0,
             "scan":{"windows":1,"classified":1},"tags":{"names":["C"],"frameSeconds":0.04,"probabilities":[[0.8]]},
             "segments":[{"label":"BC","interval":[0.3,3.7],"confidence":0.87,"fullPredictions":{"BC":0.87},
               "intervalSource":"elements","ending":3.6,"elements":[{"name":"C","start":3.4,"end":3.7,"confidence":0.9}],
               "elementSequence":"C","elementsAgree":true,"labelFromElements":"BC","embedding":[0.1],"mapPosition":[0.2,0.3]}]}
            """);
        var result = analysis.ReadResult();
        var segment = Assert.Single(result.Segments);
        Assert.Equal(0.87, segment.FullPredictions!["BC"]);
        Assert.Equal(0.87, segment.Confidence);
        Assert.Equal("C", Assert.Single(segment.Elements!).Name);
        Assert.Equal(0.1, Assert.Single(segment.Embedding!));
        Assert.Equal(0.3, segment.MapPosition![1]);
        Assert.Equal(0.8, result.Tags!.Probabilities[0][0]);
        Assert.Equal(1, result.Scan!.Classified);
    }

    [Theory]
    [InlineData("""{"duration":4,"segments":[{"interval":[0,5]}]}""")]
    [InlineData("""{"duration":4,"model":{},"representantId":0,"segments":[]}""")]
    [InlineData("""{"duration":4,"model":{},"representantId":0,"segments":[{"interval":[0,4],"confidence":89,"fullPredictions":{}}]}""")]
    public async Task RejectsMalformedResultsBeforeWriting(string json) =>
        await Assert.ThrowsAsync<InvalidDataException>(() => Store(json));
}
