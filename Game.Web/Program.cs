using Game.IoC;
using GameServer.Auth.Application;
using GameServer.Auth.Domain;
using GameServer.Auth.Infrastructure;
using GameServer.Endpoint;
using GameServer.IoC;
using GameServer.Messaging;
using GameServer.Pregame;
using GameServer.Resharding;
using GameServer.Routing;
using GameServer.Scaling;
using GameServer.Workers;

namespace GameWeb;

public static class Program
{
    public static int Main(string[] arguments)
    {
        var matchmakingConfiguration = MatchmakingConfiguration.CreateDefault();
        RuleBook book;
        ServerOptions options;
        try
        {
            options = ServerOptions.Parse(arguments);
            var path = Environment.GetEnvironmentVariable("GAME_RULES_FILE");
            book = string.IsNullOrWhiteSpace(path)
                ? DuelBalance.Create(matchmakingConfiguration)
                : DuelBalance.Parse(matchmakingConfiguration, File.ReadAllText(path));
        }
        catch (Exception exception)
        {
            Console.Error.WriteLine($"Configuration error: {exception.Message}");
            return 1;
        }

        new App.Scopes.InitCommand().Execute();
        new RegisterIoCDependencyGameItemPipeline().Execute();
        new RegisterIoCDependencyServerItemAdapters().Execute();
        new RegisterIoCDependencyServerRouter().Execute();

        AuthConfiguration authConfiguration = AuthEnvironment.Read();
        AuthDomainEventBus eventBus = new();
        TimeProvider timeProvider = TimeProvider.System;
        AuthProfile auth = new(authConfiguration, AuthStorage.Persistent(authConfiguration.StoragePath),
            new MailpitSmtpVerificationCodeMailGateway(authConfiguration.Smtp), timeProvider, eventBus);
        new RegisterIoCDependencyAuth(auth).Execute();
        var authModule = Ioc.Resolve<AuthModule>(RegisterIoCDependencyAuth.ModuleKey);

        JsonServerCommandDeserializer commandDeserializer = new(timeProvider);
        GameWorkerSettings workerSettings = GameWorkerSettings.CreateDefault();
        ReshardingTable reshardingTable = new(options.WorkerCount);
        InMemorySnapshotStore snapshotStore = new();
        RecordingConsoleOverflowSink overflowSink = new();
        WorkerPool workerPool = new(
            workerSettings,
            timeProvider,
            new NullGameTerminationObserver(),
            commandDeserializer,
            new DefaultGameFactory(),
            new JsonServerSnapshotCodec(),
            overflowSink,
            snapshotStore);

        PrimaryRouter primaryRouter = new(
            Enumerable.Range(0, options.WorkerCount)
                .Select(_ => (IMessageQueueWriter<InboundMessage>)new BoundedMessageQueue<InboundMessage>(64))
                .ToArray(),
            reshardingTable);
        workerPool.AttachRouter(primaryRouter);

        try
        {
            Array.ForEach(Enumerable.Range(0, options.WorkerCount).ToArray(), _ => workerPool.StartWorker());

            new RegisterIoCDependencyPregame(
                authModule.PregameEntryGateway,
                workerPool,
                primaryRouter,
                commandDeserializer,
                matchmakingConfiguration,
                eventBus,
                timeProvider, book).Execute();

            var matchScopes = Ioc.Resolve<IMatchScopeReader>(RegisterIoCDependencyPregame.ScopeReaderKey);
            using MatchTickCoordinator tickCoordinator =
                Ioc.Resolve<MatchTickCoordinator>(RegisterIoCDependencyPregame.TickCoordinatorKey);
            PregameHttpRouteHandler pregameHttpHandler =
                Ioc.Resolve<PregameHttpRouteHandler>(RegisterIoCDependencyPregame.HttpHandlerKey);
            var authHttpHandler = Ioc.Resolve<IHttpRequestHandler>(RegisterIoCDependencyAuth.HttpHandlerKey);
            StaticFileHttpRouteHandler staticFileHandler = new(options.WebRootDirectory);
            HttpRouteTable compositeHandler = new([
                authHttpHandler,
            pregameHttpHandler,
            staticFileHandler
            ]);

            var sessionAuthenticator = Ioc.Resolve<IAuthenticator>(RegisterIoCDependencyAuth.SessionAuthenticatorKey);
            GameItemOwnershipAdmissionRule ownershipRule = new(matchScopes.TryGetGameScopeById, commandDeserializer.Permissions);
            Endpoint endpoint = new(
                sessionAuthenticator,
                new InboundMessageParser(),
                primaryRouter,
                new PermissiveRateLimiter(),
                timeProvider,
                [ownershipRule.Evaluate]);

            using HttpListenerEndpointAdapter httpAdapter = new(
                endpoint,
                options.Port,
                compositeHandler,
                options.BindAddress);

            tickCoordinator.Start();
            httpAdapter.Start();

            Console.WriteLine(
                $"Server started: bind={options.BindAddress}, port={options.Port}, workers={options.WorkerCount}, storage={authConfiguration.StoragePath}, smtp={authConfiguration.SmtpHost}:{authConfiguration.SmtpPort}");
            Console.WriteLine($"Web interface: http://{options.BindAddress}:{options.Port}/ui/");
            Console.WriteLine($"Health endpoint: http://{options.BindAddress}:{options.Port}/");

            using ManualResetEventSlim shutdownEvent = new(false);
            void Shutdown(object? sender, ConsoleCancelEventArgs eventArgs)
            {
                eventArgs.Cancel = true;
                shutdownEvent.Set();
            }
            Console.CancelKeyPress += Shutdown;
            try
            {
                shutdownEvent.Wait();
            }
            finally
            {
                Console.CancelKeyPress -= Shutdown;
            }
            return 0;
        }
        finally
        {
            workerPool.StopAll();
        }
    }

    private sealed class RecordingConsoleOverflowSink : ITransitOverflowSink
    {
        public void Overflow(InboundMessage message, IMessageQueueWriter<InboundMessage> targetWriter)
        {
            Console.Error.WriteLine($"Transit overflow: game_id={message.GameId}, command={message.CommandName}");
        }
    }
}
