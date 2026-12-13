using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace Winton.Extensions.Configuration.Consul.Parsers;

public class JsonConfigurationParserTests
{
    private readonly JsonConfigurationParser _parser = new();

    public sealed class Parse : JsonConfigurationParserTests
    {
        public static IEnumerable<Func<(string Json, Dictionary<string, string?> Expected)>> TestCases()
        {
            yield return () => ("{\"Key\": \"Value\"}", new Dictionary<string, string?> { { "Key", "Value" } });
            yield return () => (
                "{\"parent\": {\"child\": \"Value\"} }",
                new Dictionary<string, string?> { { "parent:child", "Value" } });
            yield return () => (
                "{\"server\": {\"ip\": \"192.168.0.1\", \"port\": 5000} }",
                new Dictionary<string, string?> { { "server:ip", "192.168.0.1" }, { "server:port", "5000" } });
            yield return () => (
                "{\"Key/WithSlash\": \"Value\"}",
                new Dictionary<string, string?> { { "Key/WithSlash", "Value" } });
            yield return () => ("{\"Key\": null}", new Dictionary<string, string?> { { "Key", string.Empty } });
            yield return () => (
                "{\"list\": [\"a\", {\"b\": \"c\"}]}",
                new Dictionary<string, string?> { { "list:0", "a" }, { "list:1:b", "c" } });
        }

        [Test]
        [MethodDataSource(nameof(TestCases))]
        public async Task ShouldParseSimpleJsonFromStream(string json, Dictionary<string, string?> expected)
        {
            using Stream stream = new MemoryStream(Encoding.UTF8.GetBytes(json));

            var result = _parser.Parse(stream);

            await Assert.That(result).IsEquivalentTo(expected);
        }
    }
}
