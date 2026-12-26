using Game.IoC;
using GameServer.Auth.Domain;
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

    private readonly AuthConfiguration _configuration;
    private readonly IVerificationCodeMailGateway _mailGateway;
    private readonly TimeProvider _timeProvider;
    private readonly Func<AuthConfiguration, IVerificationCodeMailGateway, TimeProvider, AuthModule> _moduleFactory;

    public RegisterIoCDependencyAuth()
        : this(AuthConfiguration.FromEnvironment(), TimeProvider.System)
    {
    }

    public RegisterIoCDependencyAuth(AuthConfiguration configuration, TimeProvider timeProvider)
        : this(
            configuration,
            new MailpitSmtpVerificationCodeMailGateway(configuration),
            timeProvider,
            (settings, gateway, clock) => AuthModuleFactory.CreatePersistent(settings, gateway, clock))
    {
    }

    public RegisterIoCDependencyAuth(
        AuthConfiguration configuration,
        IVerificationCodeMailGateway mailGateway,
        TimeProvider timeProvider)
        : this(configuration, mailGateway, timeProvider, (settings, gateway, clock) => AuthModuleFactory.Create(settings, gateway, clock))
    {
    }

    private RegisterIoCDependencyAuth(
        AuthConfiguration configuration,
        IVerificationCodeMailGateway mailGateway,
        TimeProvider timeProvider,
        Func<AuthConfiguration, IVerificationCodeMailGateway, TimeProvider, AuthModule> moduleFactory)
    {
        _configuration = (configuration ?? throw new ArgumentNullException(nameof(configuration))).ValidateAuthentication();
        _mailGateway = mailGateway ?? throw new ArgumentNullException(nameof(mailGateway));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _moduleFactory = moduleFactory ?? throw new ArgumentNullException(nameof(moduleFactory));
    }

    public void Execute()
    {
        AuthModule module = _moduleFactory(_configuration, _mailGateway, _timeProvider);
        SessionTokenAuthenticator sessionAuthenticator = new(module.SessionService);
        AuthHttpRouteHandler httpHandler = new(module.AuthService);

        RegisterScopedInstance(ConfigurationKey, _configuration);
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
