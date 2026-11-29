using Amber.Domain.Users.Entities;
using Amber.Domain.Users.ValueObjects;

namespace Amber.Application.Users.Dto;

public record UserInformationDto(
    UserId Id,
    string Username,
    string FirstName,
    string LastName,
    string Email,
    bool IsEmailVerified
)
{
    public static UserInformationDto FromUser(User user) =>
        new(
            Id: user.Id,
            Username: user.Username.Value,
            FirstName: user.FirstName,
            LastName: user.LastName,
            Email: user.Email.Value,
            IsEmailVerified: user.IsEmailVerified
        );
}
