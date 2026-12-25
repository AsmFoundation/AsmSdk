// The same function on Amazon's own packages, the way their template writes it.
using System.Text.Json.Serialization;
using Amazon.Lambda.APIGatewayEvents;
using Amazon.Lambda.Core;
using Amazon.Lambda.RuntimeSupport;
using Amazon.Lambda.Serialization.SystemTextJson;

await LambdaBootstrapBuilder
    .Create<APIGatewayHttpApiV2ProxyRequest, APIGatewayHttpApiV2ProxyResponse>(Answer, new SourceGeneratorLambdaJsonSerializer<Json>())
    .Build().RunAsync();

// The function itself: the same chart as in all the others.
static APIGatewayHttpApiV2ProxyResponse Answer(APIGatewayHttpApiV2ProxyRequest request, ILambdaContext context) => new()
{
    StatusCode = 200,
    Headers = new Dictionary<string, string> { ["content-type"] = "image/svg+xml" },
    Body = Chart.Svg(request.RawQueryString ?? ""),
};

/// <summary>JSON code written while the project is compiled, for the types Amazon's package has for a link's request.</summary>
[JsonSerializable(typeof(APIGatewayHttpApiV2ProxyRequest)), JsonSerializable(typeof(APIGatewayHttpApiV2ProxyResponse))]
partial class Json : JsonSerializerContext;
