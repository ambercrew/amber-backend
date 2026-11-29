using Amber.Application.Queries.AreCredentialsValid;
using Amber.Application.Users.Commands.RefreshUserSession;
using Amber.Application.Users.Commands.ResendEmailVerificationCode;
using Amber.Application.Users.Commands.RevokeUserSession;
using Amber.Application.Users.Commands.SignInWithGoogle;
using Amber.Application.Users.Commands.SignOutUser;
using Amber.Application.Users.Commands.SignUpUser;
using Amber.Application.Users.Commands.StartUserSession;
using Amber.Application.Users.Commands.UpdatePassword;
using Amber.Application.Users.Commands.VerifyUserEmail;
using Amber.Application.Users.Dto;
using Amber.Application.Users.Queries.AreCredentialsValid;
using Amber.Application.Users.Queries.GetUserByUsername;
using Amber.Domain.Users.ValueObjects;
using Amber.WebApi.Exceptions;
using Amber.WebApi.Extensions;
using Amber.WebApi.Users.Dto;
using LiteBus.Commands.Abstractions;
using LiteBus.Queries.Abstractions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;

namespace Amber.WebApi.Users;

[ApiController]
[Route(Constants.RouteTemplate)]
[EnableRateLimiting(Constants.Policies.AuthRateLimitingPolicyName)]
public class AuthController(
    ILogger<AuthController> logger,
    ICommandMediator commandMediator,
    IQueryMediator queryMediator,
    JwtTokenService jwtTokenService
) : ControllerBase
{
    [HttpPost("sign-up")]
    [AllowAnonymous]
    [ProducesResponseType<SignInResponseDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesErrorResponseType(typeof(ProblemDetails))]
    public async Task<IActionResult> SignUpAsync(SignUpDto signUpDto)
    {
        EnsureClientSupportsRefreshTokens();
        var user = await commandMediator.SendAsync(new SignUpUserCommand(signUpDto));
        return Ok(await StartSessionAsync(user));
    }

    [HttpPost("update-password")]
    [Authorize]
    [ProducesResponseType<SignInResponseDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> UpdatePasswordAsync(UpdatePasswordDto updatePasswordDto)
    {
        var username = this.GetSignedInUserUsername();
        var user = await commandMediator.SendAsync(
            new UpdatePasswordCommand(updatePasswordDto, username)
        );

        // Every session was just revoked, the caller's included, so it gets a new one.
        return Ok(await StartSessionAsync(user));
    }

    [HttpPost("sign-in")]
    [AllowAnonymous]
    [ProducesResponseType<SignInResponseDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> SignInAsync(SignInDto signInDto)
    {
        EnsureClientSupportsRefreshTokens();
        var validCredentials = await queryMediator.QueryAsync(
            new AreCredentialsValidQuery(signInDto)
        );
        if (validCredentials)
        {
            var user = await queryMediator.QueryAsync(
                new GetUserByUsernameQuery(new Username(signInDto.Username))
            );
            return Ok(await StartSessionAsync(user));
        }

        return Unauthorized();
    }

    [HttpPost("google-sign-in")]
    [AllowAnonymous]
    [ProducesResponseType<SignInResponseDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesErrorResponseType(typeof(ProblemDetails))]
    public async Task<IActionResult> GoogleSignInAsync(GoogleSignInDto googleSignInDto)
    {
        EnsureClientSupportsRefreshTokens();
        var user = await commandMediator.SendAsync(new SignInWithGoogleCommand(googleSignInDto));
        return Ok(await StartSessionAsync(user));
    }

    [Authorize]
    [HttpPost("verify-email")]
    [ProducesResponseType<SignInResponseDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesErrorResponseType(typeof(ProblemDetails))]
    public async Task<IActionResult> VerifyUserEmailAsync(VerifyEmailDto verifyEmailDto)
    {
        var username = this.GetSignedInUserUsername();
        await commandMediator.SendAsync(new VerifyUserEmailCommand(username, verifyEmailDto));

        // Issuing a new token to give the user the correct role.
        var user = await queryMediator.QueryAsync(new GetUserByUsernameQuery(username));

        // The session keeps its refresh token; only the access token changes. It keeps the
        // presented token's issue time, so a sign-out racing this request still ends it.
        var token = jwtTokenService.CreateToken(
            user,
            this.GetSignedInSessionId(),
            this.GetSignedInTokenIssuedAt()
        );
        return Ok(new SignInResponseDto(user, token));
    }

    /// <summary>
    /// Swaps a refresh token for a new access token and refresh token. Presenting a refresh token
    /// that was already used revokes its session.
    /// </summary>
    [HttpPost("refresh")]
    [AllowAnonymous]
    [EnableRateLimiting(Constants.Policies.SessionRateLimitingPolicyName)]
    [ProducesResponseType<SignInResponseDto>(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> RefreshAsync(RefreshSessionDto refreshSessionDto)
    {
        var refreshed = await commandMediator.SendAsync(
            new RefreshUserSessionCommand(refreshSessionDto.RefreshToken)
        );

        return Ok(
            new SignInResponseDto(
                refreshed.User,
                jwtTokenService.CreateToken(
                    refreshed.User,
                    refreshed.Session.SessionId,
                    refreshed.IssuedAt
                ),
                refreshed.Session.RefreshToken
            )
        );
    }

    /// <summary>
    /// Old clients only understand long-lived tokens and would be signed out every few minutes, so
    /// they're told to update instead of signed in.
    /// </summary>
    private void EnsureClientSupportsRefreshTokens()
    {
        if (!Request.Headers.ContainsKey(Constants.Headers.SupportsRefreshTokens))
        {
            throw new ClientUpgradeRequiredException("Please update the app to sign in.");
        }
    }

    private async Task<SignInResponseDto> StartSessionAsync(UserInformationDto user)
    {
        logger.LogInformation("User with username '{Username}' signed-in.", user.Username);

        var session = await commandMediator.SendAsync(new StartUserSessionCommand(user.Id));
        return new SignInResponseDto(
            user,
            jwtTokenService.CreateToken(user, session.SessionId),
            session.RefreshToken
        );
    }

    [Authorize]
    [HttpPost("resend-verification")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesErrorResponseType(typeof(ProblemDetails))]
    public async Task<IActionResult> ResendEmailVerificationCodeAsync()
    {
        var username = this.GetSignedInUserUsername();
        await commandMediator.SendAsync(new ResendEmailVerificationCodeCommand(username));
        return Ok();
    }

    /// <summary>Ends the caller's session.</summary>
    [HttpPost("sign-out")]
    [Authorize]
    public async Task<IActionResult> SignOutAsync()
    {
        var username = this.GetSignedInUserUsername();
        await commandMediator.SendAsync(
            new RevokeUserSessionCommand(this.GetSignedInUserId(), this.GetSignedInSessionId())
        );

        logger.LogInformation("User with username '{Username}' signed-out.", username);

        return Ok();
    }

    [HttpPost("sign-out-all")]
    [Authorize]
    public async Task<IActionResult> SignOutAllAsync()
    {
        var username = this.GetSignedInUserUsername();
        await commandMediator.SendAsync(new SignOutUserCommand(username));

        logger.LogInformation("User with username '{Username}' signed-out everywhere.", username);

        return Ok();
    }
}
