namespace FlowFocus.Core.Services;

/// <summary>
/// Контекст текущего аутентифицированного пользователя в рамках запроса или Blazor-сессии.
/// </summary>
public interface ICurrentUserService
{
    Guid? UserId { get; }
    string? Email { get; }
    string? DisplayName { get; }
    bool IsAuthenticated { get; }
}
