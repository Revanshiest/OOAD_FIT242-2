namespace GameServer.Auth.Domain;

public readonly record struct AuthFlowType(string Value)
{
    public static AuthFlowType Registration => new(nameof(Registration));
    public static AuthFlowType Login => new(nameof(Login));

    public override string ToString() => Value;
}
