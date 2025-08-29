namespace RankMonkey.Config;

public record AppConfig(ConnectionStringsConfig ConnectionStrings, JwtConfig Jwt, Authentication Authentication);

public record Authentication(GoogleClientInfo Google);

public record GoogleClientInfo(string ClientId, string ClientSecret);

public record ConnectionStringsConfig(string DefaultConnection);

public record JwtConfig(string Issuer, string Audience);