using System;
using System.Collections.Generic;
using System.Net;
using System.Threading.Tasks;
using Consul;

namespace Winton.Extensions.Configuration.Consul.Extensions;

public class KVPairQueryResultExtensionsTests
{
    public sealed class HasValue : KVPairQueryResultExtensionsTests
    {
        public static IEnumerable<Func<(QueryResult<KVPair[]>? QueryResult, bool Expected)>> TestCases()
        {
            yield return () => (null, false);
            yield return () => (new QueryResult<KVPair[]> { StatusCode = HttpStatusCode.NotFound }, false);
            yield return () => (new QueryResult<KVPair[]> { Response = null!, StatusCode = HttpStatusCode.OK }, false);
            yield return () => (new QueryResult<KVPair[]> { Response = [], StatusCode = HttpStatusCode.OK }, false);
            yield return () => (
                new QueryResult<KVPair[]> { Response = [new KVPair("Key") { Value = null }], StatusCode = HttpStatusCode.OK },
                false);
            yield return () => (
                new QueryResult<KVPair[]> { Response = [new KVPair("Key/")], StatusCode = HttpStatusCode.OK },
                false);
            yield return () => (
                new QueryResult<KVPair[]> { Response = [new KVPair("Key") { Value = [] }], StatusCode = HttpStatusCode.OK },
                false);
            yield return () => (
                new QueryResult<KVPair[]> { Response = [new KVPair("Key") { Value = [1] }], StatusCode = HttpStatusCode.OK },
                true);
            yield return () => (
                new QueryResult<KVPair[]>
                {
                    Response = [new KVPair("Key1") { Value = [1] }, new KVPair("Key2")],
                    StatusCode = HttpStatusCode.OK
                },
                true);
            yield return () => (
                new QueryResult<KVPair[]>
                {
                    Response = [new KVPair("Key1") { Value = [1] }, new KVPair("Key2/")],
                    StatusCode = HttpStatusCode.OK
                },
                true);
        }

        [Test]
        [MethodDataSource(nameof(TestCases))]
        public async Task ShouldBeTrueWhenThereIsAtLeastOneLeafNodeWithSomeData(
            QueryResult<KVPair[]>? queryResult,
            bool expected)
        {
            var hasValue = queryResult!.HasValue();

            await Assert.That(hasValue).IsEqualTo(expected);
        }
    }

    public class ToConfigDictionary : KVPairQueryResultExtensionsTests
    {
        [Test]
        public async Task ShouldBeEmptyIfResponseIsNull()
        {
            var result = new QueryResult<KVPair[]> { StatusCode = HttpStatusCode.OK };

            var config = result.ToConfigDictionary(_ => new Dictionary<string, string?> { { "key", "value" } });

            await Assert.That(config).IsEmpty();
        }

        [Test]
        public async Task ShouldNotParseIfConfigBytesIsNull()
        {
            var result = new QueryResult<KVPair[]>
            {
                Response = [new KVPair("path/test") { Value = [] }],
                StatusCode = HttpStatusCode.OK
            };

            var config = result.ToConfigDictionary(_ => new Dictionary<string, string?> { { "key", "value" } });

            await Assert.That(config).IsEmpty();
        }

        [Test]
        [Arguments("Key")]
        [Arguments("KEY")]
        [Arguments("key")]
        [Arguments("KeY")]
        public async Task ShouldParseIntoCaseInsensitiveDictionary(string key)
        {
            var result = new QueryResult<KVPair[]>
            {
                Response = [new KVPair("path/test") { Value = [1] }],
                StatusCode = HttpStatusCode.OK
            };

            var config = result.ToConfigDictionary(_ => new Dictionary<string, string?> { { "kEy", "value" } });

            await Assert.That(config).ContainsKey(key);
        }
    }
}
