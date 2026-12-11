using AxonDrive.Domain.Entities;

namespace AxonDrive.Application.Interfaces;

public interface IUserRepository
{
    Task<User?> GetByUsernameAsync(string username);
}