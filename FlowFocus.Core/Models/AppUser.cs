namespace FlowFocus.Core.Models;

/// <summary>
/// Зарегистрированный пользователь веб-приложения (аутентификация через Google).
/// </summary>
public class AppUser
{
    public Guid Id { get; set; }

    /// <summary>Уникальный неизменяемый идентификатор пользователя Google (claim sub).</summary>
    public string GoogleSubjectId { get; set; } = string.Empty;

    public string Email { get; set; } = string.Empty;
    public string? DisplayName { get; set; }
    public string? AvatarUrl { get; set; }

    public DateTime CreatedAtUtc { get; set; }
    public DateTime LastLoginAtUtc { get; set; }
}
