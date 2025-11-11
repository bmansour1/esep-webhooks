using System;
using System.Net.Http;
using System.Text;
using System.Threading.Tasks;
using Amazon.Lambda.Core;
using Amazon.Lambda.APIGatewayEvents;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Collections.Generic;

[assembly: LambdaSerializer(typeof(Amazon.Lambda.Serialization.SystemTextJson.DefaultLambdaJsonSerializer))]

namespace EsepWebhook
{
    public class Function
    {
        private static readonly HttpClient http = new HttpClient();

        public async Task<APIGatewayProxyResponse> FunctionHandler(APIGatewayProxyRequest request, ILambdaContext context)
        {
            var slackUrl = Environment.GetEnvironmentVariable("SLACK_URL");
            if (string.IsNullOrWhiteSpace(slackUrl))
                return Resp(500, "Missing SLACK_URL");

            try
            {
                // 1) Get raw body from API Gateway (proxy integration)
                var bodyRaw = request?.Body ?? string.Empty;

                // 2) GitHub should be application/json, but be defensive:
                //    if someone set x-www-form-urlencoded, it arrives as "payload=<json>"
                if (bodyRaw.StartsWith("payload=", StringComparison.OrdinalIgnoreCase))
                {
                    // URL-decode after "payload="
                    bodyRaw = Uri.UnescapeDataString(bodyRaw.Substring("payload=".Length));
                }

                // 3) Parse JSON safely
                var payload = string.IsNullOrWhiteSpace(bodyRaw) ? new JObject() : JObject.Parse(bodyRaw);

                // Handle GitHub ping
                if (payload["zen"] != null && payload["hook_id"] != null)
                {
                    await Post(slackUrl, ":satellite_antenna: GitHub webhook ping received.");
                    return Resp(200, "pong");
                }

                // Issues event: { action, issue: { html_url } }
                var issueUrl = payload.SelectToken("issue.html_url")?.ToString();
                var action   = payload["action"]?.ToString();

                if (!string.IsNullOrEmpty(issueUrl))
                {
                    var msg = $"Issue created: {issueUrl}";
                    await Post(slackUrl, msg);
                    return Resp(200, "ok");
                }

                // Fallback: show a short preview to help debug what arrived
                var preview = bodyRaw.Length > 200 ? bodyRaw[..200] + "..." : bodyRaw;
                await Post(slackUrl, $":information_source: Received non-issues payload.\n```{preview}```");
                return Resp(200, "received");
            }
            catch (Exception ex)
            {
                await SafePost(slackUrl, $":warning: Lambda error: `{ex.Message}`");
                return Resp(500, "error");
            }
        }

        private static async Task Post(string url, string text)
        {
            var content = new StringContent(JsonConvert.SerializeObject(new { text }), Encoding.UTF8, "application/json");
            var resp = await http.PostAsync(url, content);
            resp.EnsureSuccessStatusCode();
        }

        private static async Task SafePost(string url, string text)
        {
            try { await Post(url, text); } catch { /* swallow */ }
        }

        private static APIGatewayProxyResponse Resp(int code, string body) =>
    new APIGatewayProxyResponse
    {
        StatusCode = code,
        Body = $"\"{body}\"",
        Headers = new Dictionary<string, string> { { "Content-Type", "application/json" } }
    };
    }
}
