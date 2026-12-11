using AxonDrive.Application.DTOs;

namespace AxonDrive.Application.Interfaces;

public interface IAuthenticationService
{
    Task<LoginResponse> LoginAsync(
        LoginRequest request);
}