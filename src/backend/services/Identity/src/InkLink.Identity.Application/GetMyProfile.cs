using InkLink.Identity.Domain;

namespace InkLink.Identity.Application;

public interface ICurrentUser { Guid? UserId { get; } }
public interface IProfileReader
{
    Task<Profile?> FindByIdAsync(Guid id, CancellationToken cancellationToken);
}
/// <summary>Perfil com a foto (512 px) e a miniatura (128 px); endereços assinados para foto privada.</summary>
public sealed record ProfileResponse(Guid Id, string DisplayName, string[] Roles, string? PhotoUrl = null, string? PhotoThumbnailUrl = null);
/// <summary>PendingRegistration: conta do cadastro ainda sem confirmação (decisão 0020); as APIs privadas a recusam.</summary>
public enum ProfileStatus { Found, Unauthenticated, NotFound, PendingRegistration }
public sealed record ProfileResult(ProfileStatus Status, ProfileResponse? Profile = null);

public sealed class GetMyProfile(ICurrentUser currentUser, IProfileReader profiles, IProfilePhotos photos)
{
    public async Task<ProfileResult> ExecuteAsync(CancellationToken cancellationToken = default)
    {
        if (currentUser.UserId is not { } id || id == Guid.Empty)
            return new(ProfileStatus.Unauthenticated);
        var profile = await profiles.FindByIdAsync(id, cancellationToken);
        if (profile is null) return new(ProfileStatus.NotFound);
        if (profile.RegistrationPending) return new(ProfileStatus.PendingRegistration);
        var photo = await photos.ResolveAsync(profile.PhotoKey, profile.PhotoPublic, cancellationToken);
        var roles = new List<string> { "Client" };
        if (profile.IsArtist) roles.Add("Artist");
        if (profile.IsAdmin) roles.Add("Admin");
        return new(ProfileStatus.Found, new(profile.Id, profile.DisplayName, roles.ToArray(), photo?.Url, photo?.ThumbnailUrl));
    }
}
