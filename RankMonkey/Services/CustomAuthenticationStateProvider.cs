using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.IdentityModel.Tokens;

namespace RankMonkey.Services
{
    public class CustomAuthenticationStateProvider : AuthenticationStateProvider
    {
        private readonly IHttpContextAccessor _httpContextAccessor;
        private readonly string _jwtTokenKey = "jwt_token";
        private ClaimsPrincipal _anonymous = new ClaimsPrincipal(new ClaimsIdentity());
        private readonly string _jwtSecretKey;

        public CustomAuthenticationStateProvider(IHttpContextAccessor httpContextAccessor, IConfiguration configuration)
        {
            _httpContextAccessor = httpContextAccessor;
            _jwtSecretKey = configuration["Jwt:SecretKey"] ?? throw new InvalidOperationException();
        }

        public override Task<AuthenticationState> GetAuthenticationStateAsync()
        {
            var jwtToken = _httpContextAccessor.HttpContext.Request.Cookies[_jwtTokenKey];
            if (string.IsNullOrEmpty(jwtToken))
            {
                return Task.FromResult(new AuthenticationState(_anonymous));
            }

            var claimsPrincipal = ValidateToken(jwtToken);
            var authState = new AuthenticationState(claimsPrincipal);
            return Task.FromResult(authState);
        }

        private ClaimsPrincipal ValidateToken(string jwtToken)
        {
            try
            {
                var tokenHandler = new JwtSecurityTokenHandler();
                var key = Encoding.UTF8.GetBytes(_jwtSecretKey); // Ensure this matches the encoding in JwtService
                var validationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(key),
                    ValidateIssuer = false,
                    ValidateAudience = false,
                    RequireSignedTokens = true, // Ensure tokens are signed
                    ValidateLifetime = true, // Validate token expiration
                    ClockSkew = TimeSpan.Zero // Adjust as needed
                };

                var principal = tokenHandler.ValidateToken(jwtToken, validationParameters, out _);
                return principal;
            }
            catch (Exception e)
            {
                Console.WriteLine($"Token validation failed: {e.Message}");
                return _anonymous;
            }
        }

        public async Task Logout()
        {
            NotifyAuthenticationStateChanged(Task.FromResult(new AuthenticationState(_anonymous)));
        }
    }
}