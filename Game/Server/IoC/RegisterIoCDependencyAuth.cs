using Game.IoC;
using GameServer.Auth.Application;
using GameServer.Auth.Infrastructure;
using GameServer.Auth.Ports;
using GameServer.Endpoint;

namespace GameServer.IoC;

public sealed class RegisterIoCDependencyAuth : ICommand
{
    public const string ConfigurationKey = "Server.Auth.Configuration";
    public const string ModuleKey = "Server.Auth.Module";
    public const string ServiceKey = "Server.Auth.Service";
    public const string SessionAuthenticatorKey = "Server.Auth.SessionAuthenticator";
    public const string PregameEntryGatewayKey = "Server.Auth.PregameEntryGateway";
    public const string HttpHandlerKey = "Server.Auth.HttpHandler";
    public const string CompositeAuthenticatorKey = "Server.Auth.CompositeAuthenticator";

    private readonly AuthProfile _profile;

    public RegisterIoCDependencyAuth() : this(AuthConfiguration.FromEnvironment(), TimeProvider.System)
    {
    }

    public RegisterIoCDependencyAuth(AuthConfiguration configuration, TimeProvider timeProvider)
        : this(new AuthProfile(configuration, AuthStorage.Persistent(configuration.StoragePath),
            new MailpitSmtpVerificationCodeMailGateway(configuration.Smtp), timeProvider, new AuthDomainEventBus()))
    {
    }

    public RegisterIoCDependencyAuth(AuthConfiguration configuration, IVerificationCodeMailGateway mailGateway,
        TimeProvider timeProvider)
        : this(new AuthProfile(configuration, AuthStorage.InMemory(), mailGateway, timeProvider, new AuthDomainEventBus()))
    {
    }

    public RegisterIoCDependencyAuth(AuthProfile profile) =>
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));

    public void Execute()
    {
        AuthModule module = AuthModuleFactory.Build(_profile);
        SessionTokenAuthenticator sessionAuthenticator = new(module.SessionService);
        AuthHttpRouteHandler httpHandler = new(module.AuthService);

        RegisterScopedInstance(ConfigurationKey, _profile.Settings);
        RegisterScopedInstance(ModuleKey, module);
        RegisterScopedInstance(ServiceKey, module.AuthService);
        RegisterScopedInstance(SessionAuthenticatorKey, sessionAuthenticator);
        RegisterScopedInstance(PregameEntryGatewayKey, module.PregameEntryGateway);
        RegisterScopedInstance(HttpHandlerKey, httpHandler);

        Ioc.Resolve<ICommand>("IoC.Register", CompositeAuthenticatorKey, (object[] arguments) =>
        {
            IAuthenticator[] additionalAuthenticators = arguments
                .Select(argument => argument as IAuthenticator
                    ?? throw new ArgumentException("Composite authenticator arguments must implement IAuthenticator.", nameof(arguments)))
                .ToArray();
            return new CompositeAuthenticator([sessionAuthenticator, .. additionalAuthenticators]);
        }).Execute();
    }

    private static void RegisterScopedInstance<TDependency>(string key, TDependency instance)
        where TDependency : notnull =>
        Ioc.Resolve<ICommand>("IoC.Register", key, (object[] _) => instance).Execute();
}
