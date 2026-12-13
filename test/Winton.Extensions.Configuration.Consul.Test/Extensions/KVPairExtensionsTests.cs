using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Consul;
using TUnit.Mocks;
using Winton.Extensions.Configuration.Consul.Parsers;
using static TUnit.Mocks.Arguments.Arg;

namespace Winton.Extensions.Configuration.Consul.Extensions;

public class KVPairExtensionsTests
{
    public sealed class ConvertConsulKVPairToConfig : KVPairExtensionsTests
    {
        private readonly Mock<IConfigurationParser> _parserMock = IConfigurationParser.Mock(MockBehavior.Strict);

        public static IEnumerable<Func<(string RootKey, string KvPairKey, Dictionary<string, string?> ParsedConfig, KeyValuePair<string, string?>[] Expected)>>
            ConvertConsulKVPairToConfigTestCases()
        {
            yield return () => (
                "rootKey",
                "rootKey",
                new Dictionary<string, string?> { { "Key", "value" } },
                [new KeyValuePair<string, string?>("Key", "value")]);
            yield return () => (
                "rootKey",
                "rootKey/",
                new Dictionary<string, string?> { { "Key", "value" } },
                [new KeyValuePair<string, string?>("Key", "value")]);
            yield return () => (
                "rootKey",
                "rootKey/Key",
                new Dictionary<string, string?> { { string.Empty, "value" } },
                [new KeyValuePair<string, string?>("Key", "value")]);
            yield return () => (
                "RootKey/Settings",
                "RootKey/Settings/Root/",
                new Dictionary<string, string?> { { "Key", "value" } },
                [new KeyValuePair<string, string?>("Root:Key", "value")]);
            yield return () => (
                "rootKey",
                "rootKey",
                new Dictionary<string, string?> { { "Section:Property", "value" } },
                [new KeyValuePair<string, string?>("Section:Property", "value")]);
            yield return () => (
                "rootKey",
                "rootKey/Section",
                new Dictionary<string, string?> { { "SubSection:Property", "value" } },
                [new KeyValuePair<string, string?>("Section:SubSection:Property", "value")]);
            yield return () => (
                "rootKey",
                "rootKey/Section/SubSection",
                new Dictionary<string, string?> { { "Property", "value" } },
                [new KeyValuePair<string, string?>("Section:SubSection:Property", "value")]);
            yield return () => (
                "rootKey",
                "rootKey/Section/SubSection",
                new Dictionary<string, string?> { { "Property", "1" }, { "AnotherSubSection:Property", "2" } },
                [
                    new KeyValuePair<string, string?>("Section:SubSection:Property", "1"),
                    new KeyValuePair<string, string?>("Section:SubSection:AnotherSubSection:Property", "2")
                ]);
            yield return () => (
                "path/to/rootKey",
                "path/to/rootKey",
                new Dictionary<string, string?> { { "Key", "value" } },
                [new KeyValuePair<string, string?>("Key", "value")]);
            yield return () => (
                "path/to/rootKey",
                "path/to/rootKey/",
                new Dictionary<string, string?> { { "Key", "value" } },
                [new KeyValuePair<string, string?>("Key", "value")]);
            yield return () => (
                "path/to/rootKey",
                "path/to/rootKey/Section",
                new Dictionary<string, string?> { { "Key", "value" } },
                [new KeyValuePair<string, string?>("Section:Key", "value")]);
            yield return () => (
                string.Empty,
                "Root/Section",
                new Dictionary<string, string?> { { "JsonKey/With/Slash", "value" } },
                [new KeyValuePair<string, string?>("Root:Section:JsonKey/With/Slash", "value")]);
        }

        [Test]
        [MethodDataSource(nameof(ConvertConsulKVPairToConfigTestCases))]
        public async Task ShouldConvertKVPairToConfigCorrectly(
            string rootKey,
            string kvPairKey,
            Dictionary<string, string?> parsedConfig,
            KeyValuePair<string, string?>[] expected)
        {
            _parserMock.Parse(Any<Stream>()).Returns(parsedConfig);
            var kvPair = new KVPair(kvPairKey) { Value = [1] };

            var config = kvPair.ConvertToConfig(rootKey, _parserMock.Object).ToList();

            await Assert.That(config).IsEquivalentTo(expected);
        }

        [Test]
        public async Task ShouldThrowIfTheRootKeyPointsToASingleValue()
        {
            _parserMock.Parse(Any<Stream>()).Returns(new Dictionary<string, string?> { { string.Empty, "value" } });
            var kvPair = new KVPair("rootKey") { Value = [1] };

            await Assert.That(() => kvPair.ConvertToConfig("rootKey", _parserMock.Object).ToList())
                .Throws<Exception>()
                .WithMessage(
                    "The key must not be null or empty. Ensure that there is at least one key under the root of the config or that the data there contains more than just a single value.");
        }
    }

    public sealed class HasValue : KVPairExtensionsTests
    {
        public static IEnumerable<Func<(KVPair KvPair, bool Expected)>> TestCases()
        {
            yield return () => (new KVPair("key") { Value = null }, false);
            yield return () => (new KVPair("key") { Value = [] }, false);
            yield return () => (new KVPair("key/") { Value = [1] }, false);
            yield return () => (new KVPair("key") { Value = [1] }, true);
        }

        [Test]
        [MethodDataSource(nameof(TestCases))]
        public async Task ShouldReturnTrueIfKVPairIsLeafWithNonEmptyArrayValue(KVPair kvPair, bool expected)
        {
            var hasValue = kvPair.HasValue();

            await Assert.That(hasValue).IsEqualTo(expected);
        }
    }

    public sealed class IsLeafNode : KVPairExtensionsTests
    {
        [Test]
        [Arguments("key", true)]
        [Arguments("key/", false)]
        public async Task ShouldBeTrueIfKeyDoesNotEndWithAForwardSlash(string key, bool expected)
        {
            var kvPair = new KVPair(key);

            var isLeafNode = kvPair.IsLeafNode();

            await Assert.That(isLeafNode).IsEqualTo(expected);
        }
    }
}
