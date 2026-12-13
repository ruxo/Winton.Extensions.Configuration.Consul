using System;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using Consul;
using Winton.Extensions.Configuration.Consul.Parsers;

namespace Winton.Extensions.Configuration.Consul;

public class ConsulConfigurationSourceTests
{
    public sealed class Constructor : ConsulConfigurationSourceTests
    {
        [Test]
        public async Task ShouldHaveJsonConfigurationParserByDefault()
        {
            var source = new ConsulConfigurationSource("Key");

            await Assert.That(source.Parser).IsTypeOf<JsonConfigurationParser>();
        }

        [Test]
        public async Task ShouldSetKey()
        {
            var source = new ConsulConfigurationSource("Key");

            await Assert.That(source.Key).IsEqualTo("Key");
        }

        [Test]
        public async Task ShouldSetKeyToRemoveToKeyByDefault()
        {
            var source = new ConsulConfigurationSource("Key");

            await Assert.That(source.KeyToRemove).IsEqualTo("Key");
        }

        [Test]
        public async Task ShouldSetOptionalToFalseByDefault()
        {
            var source = new ConsulConfigurationSource("Key");

            await Assert.That(source.Optional).IsFalse();
        }

        [Test]
        public async Task ShouldSetReloadOnChangeToFalseByDefault()
        {
            var source = new ConsulConfigurationSource("Key");

            await Assert.That(source.ReloadOnChange).IsFalse();
        }

        [Test]
        [Arguments(null)]
        [Arguments("")]
        [Arguments("   ")]
        public async Task ShouldThrowIfKeyIsInvalid(string? key)
        {
            await Assert.That(() => new ConsulConfigurationSource(key!))
                .Throws<ArgumentNullException>()
                .WithMessageContaining("key");
        }

        [Test]
        public async Task ShouldSetDefaultConvertConsulKVPairToConfigStrategy()
        {
            var source = new ConsulConfigurationSource("Key");
            var consulKVPair = new KVPair("key") { Value = Encoding.UTF8.GetBytes("{\"a\": \"b\", \"c\": \"d\"}") };

            var result = source.ConvertConsulKVPairToConfig(consulKVPair);

            await Assert.That(result)
                .IsEquivalentTo(new Dictionary<string, string?> { { "key:a", "b" }, { "key:c", "d" } });
        }
    }
}
