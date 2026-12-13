using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace Winton.Extensions.Configuration.Consul.Parsers;

public class SimpleConfigurationParserTests
{
    private readonly SimpleConfigurationParser _parser = new();

    public sealed class Parse : SimpleConfigurationParserTests
    {
        [Test]
        public async Task ShouldParseSimpleValueFromStream()
        {
            using Stream stream = new MemoryStream(Encoding.UTF8.GetBytes("value"));

            var result = _parser.Parse(stream);

            await Assert.That(result).IsEquivalentTo(new Dictionary<string, string?> { { string.Empty, "value" } });
        }
    }
}
