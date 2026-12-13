using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Consul;
using TUnit.Mocks;
using Winton.Extensions.Configuration.Consul.Parsers;
using static TUnit.Mocks.Arguments.Arg;

namespace Winton.Extensions.Configuration.Consul;

public class ConsulConfigurationProviderTests
{
    private readonly Mock<IKVEndpoint> _kvEndpoint;
    private readonly Mock<IConfigurationParser> _parser;
    private readonly ConsulConfigurationProvider _provider;
    private readonly IConsulConfigurationSource _source;
    private readonly List<QueryOptions> _queryOptions = [];
    private readonly System.Threading.Lock _queryOptionsLock = new();

    public ConsulConfigurationProviderTests()
    {
        _kvEndpoint = IKVEndpoint.Mock(MockBehavior.Strict);
        var consulClient = IConsulClient.Mock(MockBehavior.Strict);
        consulClient.KV.Returns(_kvEndpoint.Object);
        consulClient.Dispose().Returns();
        var consulClientFactory = IConsulClientFactory.Mock(MockBehavior.Strict);
        consulClientFactory.Create().Returns(consulClient.Object);
        _parser = IConfigurationParser.Mock(MockBehavior.Strict);
        _source = new ConsulConfigurationSource("Test")
        {
            Parser = _parser.Object
        };
        _provider = new ConsulConfigurationProvider(_source, consulClientFactory.Object);
    }

    [After(Test)]
    public void StopPolling() => _provider.Dispose();

    private static Task<QueryResult<KVPair[]>> Result(
        HttpStatusCode statusCode,
        ulong lastIndex = 0,
        KVPair[]? response = null) =>
        Task.FromResult(new QueryResult<KVPair[]> { StatusCode = statusCode, LastIndex = lastIndex, Response = response! });

    private static KVPair[] OneByteValue(string key = "Test") => [new KVPair(key) { Value = [1] }];

    private static Task<QueryResult<KVPair[]>> NeverCompletes() => new TaskCompletionSource<QueryResult<KVPair[]>>().Task;

    private (ulong WaitIndex, TimeSpan? WaitTime) Options(ulong waitIndex) => (waitIndex, _source.PollWaitTime);

    private IEnumerable<(ulong WaitIndex, TimeSpan? WaitTime)> RecordedOptions()
    {
        lock (_queryOptionsLock)
        {
            return _queryOptions.Select(o => (o.WaitIndex, o.WaitTime)).ToList();
        }
    }

    /// <summary>
    ///     Answers each call to <c>KV.List("Test", …)</c> with <paramref name="respond" />, after recording its query options.
    /// </summary>
    private void SetupKvList(Func<QueryOptions, CancellationToken, Task<QueryResult<KVPair[]>>> respond) =>
        _kvEndpoint
            .List("Test", Any<QueryOptions>(), Any<CancellationToken>())
            .ReturnsAsync((string _, QueryOptions options, CancellationToken token) =>
            {
                lock (_queryOptionsLock)
                {
                    _queryOptions.Add(options);
                }

                return respond(options, token);
            });

    /// <summary>
    ///     Answers the calls to <c>KV.List("Test", …)</c> with <paramref name="responses" /> in order.
    ///     Once they are used up, it completes <paramref name="exhausted" /> and answers with a task that never completes,
    ///     which parks the polling loop.
    /// </summary>
    private void SetupKvListSequence(
        TaskCompletionSource<bool> exhausted,
        params Func<Task<QueryResult<KVPair[]>>>[] responses)
    {
        var next = 0;
        SetupKvList((_, _) =>
        {
            var index = Interlocked.Increment(ref next) - 1;
            if (index < responses.Length)
            {
                return responses[index]();
            }

            exhausted.TrySetResult(true);
            return NeverCompletes();
        });
    }

    private void VerifyKvListCalled(Times times) =>
        _kvEndpoint.List("Test", Any<QueryOptions>(), Any<CancellationToken>()).WasCalled(times);

    public sealed class Constructor : ConsulConfigurationProviderTests
    {
        [Test]
        public async Task ShouldThrowIfParserIsNull()
        {
            var source = new ConsulConfigurationSource("Test")
            {
                Parser = null!
            };

            await Assert.That(() => new ConsulConfigurationProvider(source, IConsulClientFactory.Mock().Object))
                .Throws<ArgumentNullException>()
                .WithMessageContaining(nameof(IConsulConfigurationSource.Parser));
        }
    }

    public sealed class Dispose : ConsulConfigurationProviderTests
    {
        [Test]
        public async Task ShouldCancelPollingTaskWhenReloading()
        {
            var expectedKvCalls = 0;
            var pollingCancelled = new TaskCompletionSource<bool>();

            _source.ReloadOnChange = true;
            _source.Optional = true;
            SetupKvList((_, token) =>
            {
                if (!pollingCancelled.Task.IsCompleted)
                {
                    Interlocked.Increment(ref expectedKvCalls);
                    if (token.CanBeCanceled)
                    {
                        token.Register(() => pollingCancelled.TrySetResult(true));
                    }
                }

                return token.IsCancellationRequested
                    ? Task.FromCanceled<QueryResult<KVPair[]>>(token)
                    : Task.Delay(5).ContinueWith(_ => new QueryResult<KVPair[]> { StatusCode = HttpStatusCode.OK });
            });

            _provider.Load();

            // allow polling loop to spin up
            await Task.Delay(25);

            _provider.Dispose();

            await pollingCancelled.Task;

            // One additional call to the KV List endpoint can be made, depending on when the loop is interrupted.
            VerifyKvListCalled(Times.Between(expectedKvCalls, expectedKvCalls + 1));
        }

        [Test]
        public async Task ShouldNotThrowOnMultipleDisposeCalls()
        {
            _source.ReloadOnChange = true;
            _source.Optional = true;
            SetupKvList((_, _) => Result(HttpStatusCode.OK));

            _provider.Load();
            _provider.Dispose();

            await Assert.That(() => _provider.Dispose()).ThrowsNothing();
        }
    }

    public sealed class DoNotReloadOnChange : ConsulConfigurationProviderTests
    {
        public DoNotReloadOnChange()
        {
            _source.ReloadOnChange = false;
        }

        [Test]
        public async Task ShouldCallLoadExceptionWhenConsulReturnsBadRequest()
        {
            var calledOnLoadException = false;
            _source.OnLoadException = ctx =>
            {
                ctx.Ignore = true;
                calledOnLoadException = true;
            };
            SetupKvList((_, _) => Result(HttpStatusCode.BadRequest));

            _provider.Load();

            await Assert.That(calledOnLoadException).IsTrue();
        }

        [Test]
        public async Task ShouldCallOnLoadExceptionActionWhenLoadingThrows()
        {
            var calledOnLoadException = false;
            SetupKvList((_, _) => Task.FromException<QueryResult<KVPair[]>>(new Exception()));
            _source.OnLoadException = ctx =>
            {
                ctx.Ignore = true;
                calledOnLoadException = true;
            };

            _provider.Load();

            await Assert.That(calledOnLoadException).IsTrue();
        }

        [Test]
        public async Task ShouldHaveEmptyDataWhenConfigDoesNotExistAndIsOptional()
        {
            _source.Optional = true;
            SetupKvList((_, _) => Result(HttpStatusCode.NotFound));

            _provider.Load();

            await Assert.That(_provider.GetChildKeys([], string.Empty)).IsEmpty();
        }

        [Test]
        public async Task ShouldNotMakeABlockingCall()
        {
            _parser.Parse(Any<Stream>()).Returns(new Dictionary<string, string?> { { "Key", "Value" } });
            SetupKvList((_, _) => Result(HttpStatusCode.OK, 1234, OneByteValue()));

            _provider.Load();
            _provider.Load();

            await Assert.That(RecordedOptions()).IsEquivalentTo([Options(0), Options(0)]);
        }

        [Test]
        public async Task ShouldNotThrowExceptionIfOnLoadExceptionIsSetToIgnore()
        {
            _source.OnLoadException = ctx => ctx.Ignore = true;
            SetupKvList((_, _) =>
                Task.FromException<QueryResult<KVPair[]>>(new Exception("Failed to load from Consul agent")));

            await Assert.That(() => _provider.Load()).ThrowsNothing();
        }

        [Test]
        public async Task ShouldReloadWhenNotPolling()
        {
            _source.Optional = true;
            SetupKvList((_, _) => Result(HttpStatusCode.NotFound));

            _provider.Load();
            _provider.Load();

            VerifyKvListCalled(Times.Exactly(2));
            await Task.CompletedTask;
        }

        [Test]
        public async Task ShouldSetData()
        {
            _parser.Parse(Any<Stream>()).Returns(new Dictionary<string, string?> { { "Key", "Value" } });
            SetupKvList((_, _) => Result(HttpStatusCode.OK, response: OneByteValue()));

            _provider.Load();

            _provider.TryGet("Key", out var value);
            await Assert.That(value).IsEqualTo("Value");
        }

        [Test]
        public async Task ShouldSetLoadExceptionContextWhenExceptionDuringLoad()
        {
            ConsulLoadExceptionContext? exceptionContext = null;
            var exception = new Exception("Failed to load from Consul agent");
            SetupKvList((_, _) => Task.FromException<QueryResult<KVPair[]>>(exception));
            _source.OnLoadException = ctx =>
            {
                ctx.Ignore = true;
                exceptionContext = ctx;
            };

            _provider.Load();

            await Assert.That(exceptionContext).IsNotNull();
            await Assert.That(exceptionContext!.Source).IsSameReferenceAs(_source);
            await Assert.That(exceptionContext.Exception).IsSameReferenceAs(exception);
            await Assert.That(exceptionContext.Ignore).IsTrue();
        }

        [Test]
        public async Task ShouldThrowExceptionIfNotIgnoredByClient()
        {
            _source.OnLoadException = ctx => ctx.Ignore = false;
            SetupKvList((_, _) => Task.FromException<QueryResult<KVPair[]>>(new Exception("Error")));

            await Assert.That(() => _provider.Load()).Throws<Exception>().WithMessage("Error");
        }

        [Test]
        public async Task ShouldThrowWhenConfigDoesNotExistAndIsNotOptional()
        {
            _source.Optional = false;
            _source.OnLoadException = ctx => ctx.Ignore = false;
            SetupKvList((_, _) => Result(HttpStatusCode.NotFound));

            await Assert.That(() => _provider.Load())
                .Throws<Exception>()
                .WithMessage("The configuration for key Test was not found and is not optional.");
        }
    }

    public sealed class ReloadOnChange : ConsulConfigurationProviderTests
    {
        public ReloadOnChange()
        {
            _source.ReloadOnChange = true;
        }

        [Test]
        public async Task ShouldCallOnWatchExceptionWithCountOfConsecutiveFailures()
        {
            var exceptionContexts = new List<ConsulWatchExceptionContext>();
            _source.Optional = true;
            _source.OnWatchException = ctx =>
            {
                exceptionContexts.Add(ctx);
                return TimeSpan.Zero;
            };
            var pollingCompleted = new TaskCompletionSource<bool>();
            var exception1 = new Exception("Error during watch 1.");
            var exception2 = new Exception("Error during watch 2.");
            SetupKvListSequence(
                pollingCompleted,
                () => Result(HttpStatusCode.OK, 13),
                () => Task.FromException<QueryResult<KVPair[]>>(exception1),
                () => Task.FromException<QueryResult<KVPair[]>>(exception2));

            _provider.Load();

            await pollingCompleted.Task;

            await Assert.That(exceptionContexts.Select(c => (c.Exception, c.ConsecutiveFailureCount, c.Source)))
                .IsEquivalentTo([(exception1, 1, _source), (exception2, 2, _source)]);
        }

        [Test]
        public async Task ShouldNotOverwriteNonOptionalConfigIfDoesNotExist()
        {
            var pollingCompleted = new TaskCompletionSource<bool>();
            _source.Optional = false;
            SetupKvListSequence(
                pollingCompleted,
                () => Result(HttpStatusCode.OK, response: OneByteValue()),
                () => Result(HttpStatusCode.NotFound));
            _parser.Parse(Any<Stream>()).Returns(new Dictionary<string, string?> { { "Key", "Test" } });

            _provider.Load();

            await pollingCompleted.Task;

            await Assert.That(_provider.TryGet("Key", out _)).IsTrue();
        }

        [Test]
        public async Task ShouldNotReloadWhenPolling()
        {
            _source.Optional = true;
            SetupKvList((_, _) => Result(HttpStatusCode.OK, 13));

            _provider.Load();
            _provider.Load();

            _kvEndpoint
                .List("Test", options => options.WaitIndex == 0, Any<CancellationToken>())
                .WasCalled(Times.Once);
            await Task.CompletedTask;
        }

        [Test]
        public async Task ShouldReloadConfigWhenDataInConsulHasChanged()
        {
            var reload = new TaskCompletionSource<bool>();
            _provider
                .GetReloadToken()
                .RegisterChangeCallback(_ => reload.TrySetResult(true), new object());
            SetupKvListSequence(
                new TaskCompletionSource<bool>(),
                () => Result(HttpStatusCode.OK, 12, OneByteValue()),
                () => Result(HttpStatusCode.OK, 13, OneByteValue()));
            var parsed = new Queue<Dictionary<string, string?>>(
            [
                new Dictionary<string, string?> { { "Key", "Test" } },
                new Dictionary<string, string?> { { "Key", "Test2" } }
            ]);
            _parser.Parse(Any<Stream>()).Returns(() => parsed.Dequeue());

            _provider.Load();

            await reload.Task;

            _provider.TryGet("Key", out var value);
            await Assert.That(value).IsEqualTo("Test2");
        }

        [Test]
        public async Task ShouldResetConsecutiveFailureCountAfterASuccessfulPoll()
        {
            var exceptionContexts = new List<ConsulWatchExceptionContext>();
            _source.Optional = true;
            _source.OnWatchException = ctx =>
            {
                exceptionContexts.Add(ctx);
                return TimeSpan.Zero;
            };
            var pollingCompleted = new TaskCompletionSource<bool>();
            var exception1 = new Exception("Error during watch 1.");
            var exception2 = new Exception("Error during watch 2.");
            SetupKvListSequence(
                pollingCompleted,
                () => Result(HttpStatusCode.OK, 13),
                () => Task.FromException<QueryResult<KVPair[]>>(exception1),
                () => Result(HttpStatusCode.OK, 13),
                () => Task.FromException<QueryResult<KVPair[]>>(exception2));

            _provider.Load();

            await pollingCompleted.Task;

            await Assert.That(exceptionContexts.Select(c => (c.Exception, c.ConsecutiveFailureCount, c.Source)))
                .IsEquivalentTo([(exception1, 1, _source), (exception2, 1, _source)]);
        }

        [Test]
        public async Task ShouldResetLastIndexWhenItGoesBackwards()
        {
            _source.Optional = true;
            var pollingCompleted = new TaskCompletionSource<bool>();
            SetupKvListSequence(
                pollingCompleted,
                () => Result(HttpStatusCode.OK, 13),
                () => Result(HttpStatusCode.OK, 12));

            _provider.Load();

            await pollingCompleted.Task;

            await Assert.That(RecordedOptions()).IsEquivalentTo([Options(0), Options(13), Options(0)]);
        }

        [Test]
        public async Task ShouldSetLastIndexToOneWhenConsulReturnsIndexNotGreaterThanZero()
        {
            _source.Optional = true;
            var pollingCompleted = new TaskCompletionSource<bool>();
            SetupKvListSequence(
                pollingCompleted,
                () => Result(HttpStatusCode.OK, 13),
                () => Result(HttpStatusCode.OK, 0),
                () => Result(HttpStatusCode.OK, 0));

            _provider.Load();

            await pollingCompleted.Task;

            await Assert.That(RecordedOptions()).IsEquivalentTo([Options(0), Options(13), Options(1), Options(1)]);
        }

        [Test]
        public async Task ShouldWaitForChangesAfterInitialLoad()
        {
            _source.Optional = true;
            var pollingCompleted = new TaskCompletionSource<bool>();
            SetupKvListSequence(pollingCompleted, () => Result(HttpStatusCode.OK, 13));

            _provider.Load();

            await pollingCompleted.Task;

            await Assert.That(RecordedOptions()).IsEquivalentTo([Options(0), Options(13)]);
        }

        [Test]
        public async Task ShouldWatchForChangesIfSourceReloadOnChangesIsTrue()
        {
            var pollingCompleted = new TaskCompletionSource<bool>();
            _source.Optional = true;
            SetupKvListSequence(pollingCompleted, () => Result(HttpStatusCode.OK));

            _provider.Load();

            await pollingCompleted.Task;

            VerifyKvListCalled(Times.Exactly(2));
        }
    }

    public sealed class CustomizeConvertConsulKVPairToConfig : ConsulConfigurationProviderTests
    {
        public CustomizeConvertConsulKVPairToConfig()
        {
            _source.ReloadOnChange = false;
        }

        [Test]
        public async Task ShouldSetData()
        {
            _parser.Parse(Any<Stream>()).Throws(new Exception("Should not get here..."));
            SetupKvList((_, _) => Result(
                HttpStatusCode.OK,
                response: [new KVPair("Test/key__with__double__underscores") { Value = Encoding.UTF8.GetBytes("Value") }]));
            _source.ConvertConsulKVPairToConfig = kvPair =>
            {
                var normalizedKey = kvPair.Key
                    .Replace("__", ":")
                    .Replace(_source.KeyToRemove, string.Empty)
                    .Trim('/');

                using Stream valueStream = new MemoryStream(kvPair.Value);
                using var streamReader = new StreamReader(valueStream);
                var parsedValue = streamReader.ReadToEnd();

                return new Dictionary<string, string?> { { normalizedKey, parsedValue } };
            };

            _provider.Load();

            _provider.TryGet("key:with:double:underscores", out var value);
            await Assert.That(value).IsEqualTo("Value");
        }

        [Test]
        public async Task ShouldSetDataUsingDefinedParser()
        {
            _parser.Parse(Any<Stream>()).Returns(new Dictionary<string, string?> { { string.Empty, "Value" } });
            SetupKvList((_, _) => Result(
                HttpStatusCode.OK,
                response: [new KVPair("Test/key__with__double__underscores") { Value = Encoding.UTF8.GetBytes("Value") }]));
            _source.ConvertConsulKVPairToConfig = kvPair =>
            {
                var normalizedKey = kvPair.Key
                    .Replace("__", ":")
                    .Replace(_source.KeyToRemove, string.Empty)
                    .Trim('/');

                using Stream valueStream = new MemoryStream(kvPair.Value);
                return _source.Parser
                    .Parse(valueStream)
                    .ToDictionary(pair => $"{normalizedKey}/{pair.Key}".Trim('/'), pair => pair.Value);
            };

            _provider.Load();

            _provider.TryGet("key:with:double:underscores", out var value);
            await Assert.That(value).IsEqualTo("Value");
        }
    }
}
