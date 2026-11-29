using System.Globalization;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using GameTrack.Domain.Enums;
using GameTrack.Domain.Models;
using GameTrack.Domain.Services;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace GameTrack.Infrastructure.Security;

/// <summary>
/// Access — JWT HS256 с claims sub/role/login/iat/exp/jti.
/// Refresh — непрозрачный base64url-токен из 32 байт CSPRNG; в БД попадает
/// только его SHA-256-хеш.
/// </summary>
public sealed class JwtAuthTokenService : IAuthTokenService
{
    private static readonly JwtSecurityTokenHandler Handler = new() { MapInboundClaims = false };

    private readonly AuthOptions _options;
    private readonly TimeProvider _timeProvider;
    private readonly SymmetricSecurityKey _signingKey;

    public JwtAuthTokenService(IOptions<AuthOptions> options, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);

        _options = options.Value;
        _timeProvider = timeProvider;

        if (string.IsNullOrWhiteSpace(_options.JwtKey))
        {
            throw new InvalidOperationException("Auth:JwtKey не задан.");
        }

        _signingKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.JwtKey));
    }

    public string CreateAccessToken(UserAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);

        var now = _timeProvider.GetUtcNow();
        var expires = now.AddMinutes(_options.AccessTtlMinutes);

        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, account.Id.ToString("D", CultureInfo.InvariantCulture)),
            new("role", account.Role.ToApiValue()),
            new("login", account.Login),
            new(
                JwtRegisteredClaimNames.Iat,
                now.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture),
                ClaimValueTypes.Integer64),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N", CultureInfo.InvariantCulture))
        };

        var token = new JwtSecurityToken(
            issuer: _options.Issuer,
            audience: _options.Audience,
            claims: claims,
            notBefore: now.UtcDateTime,
            expires: expires.UtcDateTime,
            signingCredentials: new SigningCredentials(_signingKey, SecurityAlgorithms.HmacSha256));

        return Handler.WriteToken(token);
    }

    public AccessTokenPayload? ValidateAccessToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        try
        {
            var principal = Handler.ValidateToken(token, CreateValidationParameters(), out _);

            var rawId = principal.FindFirst(JwtRegisteredClaimNames.Sub)?.Value;
            var rawRole = principal.FindFirst("role")?.Value;
            var login = principal.FindFirst("login")?.Value;

            if (!Guid.TryParse(rawId, out var userId)
                || userId == Guid.Empty
                || string.IsNullOrWhiteSpace(login)
                || !UserRoleExtensions.TryParse(rawRole, out var role))
            {
                return null;
            }

            return new AccessTokenPayload(userId, login, role);
        }
        catch (Exception exception) when (exception is SecurityTokenException or ArgumentException)
        {
            return null;
        }
    }

    public RefreshTokenGrant CreateRefreshToken()
    {
        var value = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        return new RefreshTokenGrant(
            value,
            HashRefreshToken(value),
            _timeProvider.GetUtcNow().AddDays(_options.RefreshTtlDays));
    }

    public string HashRefreshToken(string token)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(token);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token))).ToLowerInvariant();
    }

    private TokenValidationParameters CreateValidationParameters() => new()
    {
        ValidateIssuer = true,
        ValidIssuer = _options.Issuer,
        ValidateAudience = true,
        ValidAudience = _options.Audience,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey = _signingKey,
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromSeconds(30)
    };
}
