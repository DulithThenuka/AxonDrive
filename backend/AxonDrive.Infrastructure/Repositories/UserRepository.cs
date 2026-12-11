using AxonDrive.Application.Interfaces;
using AxonDrive.Domain.Entities;
using AxonDrive.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;


namespace AxonDrive.Infrastructure.Repositories;


public class UserRepository : IUserRepository
{
    private readonly FleetProDbContext _context;


    public UserRepository(
        FleetProDbContext context)
    {
        _context = context;
    }


    public async Task<User?> GetByUsernameAsync(
        string username)
    {
        return await _context.Users
            .Include(x => x.UserRoles)
            .ThenInclude(x => x.Role)
            .FirstOrDefaultAsync(
                x => x.Username == username);
    }
}