using GameTrack.Api.Auth;
using GameTrack.Api.Contracts;
using GameTrack.Domain.Common;
using GameTrack.Domain.Enums;
using GameTrack.Domain.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace GameTrack.Api.Controllers;

/// <summary>
/// Администрирование аккаунтов. Доступно только роли admin: аноним получает 401,
/// пользователь с ролью user — 403 «Доступ запрещён».
/// </summary>
[ApiController]
[Authorize(Policy = AuthConstants.AdminPolicy)]
[Route("api/admin")]
[Produces("application/json")]
public sealed class AdminController : ControllerBase
{
    private readonly AuthService _auth;
    private readonly IUserContextProvider _currentUser;

    public AdminController(AuthService auth, IUserContextProvider currentUser)
    {
        _auth = auth ?? throw new ArgumentNullException(nameof(auth));
        _currentUser = currentUser ?? throw new ArgumentNullException(nameof(currentUser));
    }

    /// <summary>Постраничный список аккаунтов.</summary>
    [HttpGet("accounts")]
    [ProducesResponseType(typeof(PagedResponse<AccountResponse>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<PagedResponse<AccountResponse>>> List(
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 20,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var result = await _auth.ListAccountsAsync(page, pageSize, cancellationToken);
            return Ok(new PagedResponse<AccountResponse>(
                result.Items.Select(AccountResponse.FromDomain).ToList(),
                result.Page,
                result.PageSize,
                result.TotalCount,
                result.TotalPages,
                result.HasPrevious,
                result.HasNext));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new ApiErrorResponse(exception.Message));
        }
    }

    /// <summary>Меняет роль аккаунта.</summary>
    [HttpPatch("accounts/{id:guid}/role")]
    [ProducesResponseType(typeof(AccountResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ApiErrorResponse), StatusCodes.Status409Conflict)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<AccountResponse>> ChangeRole(
        Guid id,
        [FromBody] ChangeRoleRequest request,
        CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            return BadRequest(new ApiErrorResponse("Тело запроса обязательно."));
        }

        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        if (!UserRoleExtensions.TryParse(request.Role, out var role))
        {
            return BadRequest(new ApiErrorResponse("Роль должна быть 'user' или 'admin'."));
        }

        try
        {
            var current = _currentUser.GetRequiredUser();
            var account = await _auth.ChangeRoleAsync(
                current.UserId,
                id,
                role,
                cancellationToken);

            return Ok(AccountResponse.FromDomain(account));
        }
        catch (NotFoundException exception)
        {
            return NotFound(new ApiErrorResponse(exception.Message));
        }
        catch (ConflictException exception)
        {
            return Conflict(new ApiErrorResponse(exception.Message));
        }
        catch (ForbiddenException exception)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new ApiErrorResponse(exception.Message));
        }
        catch (ArgumentException exception)
        {
            return BadRequest(new ApiErrorResponse(exception.Message));
        }
    }
}
