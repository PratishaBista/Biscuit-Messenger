using System;
using API.Common;
using API.DTOs;
using API.Extensions;
using API.Models;
using API.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace API.Endpoints;

public static class AccountEndpoint
{
    public static RouteGroupBuilder MapAccountEndpoint(this WebApplication app)
    {
        var group = app.MapGroup("/api/account").WithTags("account");

        group.MapPost("/register", async (HttpContext context, UserManager<AppUser>
        userManager, [FromForm] string fullname, [FromForm] string email,
        [FromForm] string password, [FromForm] string username, [FromForm] IFormFile? profileImage) =>
        {
            var userFromDb = await userManager.FindByEmailAsync(email);
            if (userFromDb is not null)
            {
                return Results.BadRequest(Response<string>.Failure("User with this email already exists"));
            }

            var userByUsername = await userManager.FindByNameAsync(username);
            if (userByUsername is not null)
            {
                return Results.BadRequest(Response<string>.Failure("Username is already taken"));
            }

            string? picture = null;
            if (profileImage is not null)
            {
                var filename = await FileUpload.Upload(profileImage);
                picture = $"{context.Request.Scheme}://{context.Request.Host}/uploads/{filename}";
            }

            var user = new AppUser
            {
                Email = email,
                FullName = fullname,
                UserName = username,
                ProfileImage = picture ?? "" // Empty or null indicates default avatar
            };

            var result = await userManager.CreateAsync(user, password);

            if (!result.Succeeded)
            {
                return Results.BadRequest(Response<string>.Failure(result.Errors.Select(x => x.Description).FirstOrDefault()!));
            }

            return Results.Ok(Response<string>.Success("", "User created successfully."));
        }).DisableAntiforgery();

        group.MapPost("/login", async (UserManager<AppUser> userManager,
        TokenService tokenService, LoginDto dto) =>
        {
            if (dto is null)
            {
                return Results.BadRequest(Response<string>.Failure("Invalid login details"));
            }

            // check if email or username
            var user = await userManager.FindByEmailAsync(dto.Email) ?? await userManager.FindByNameAsync(dto.Email);
            
            if (user is null)
            {
                return Results.BadRequest(Response<string>.Failure("User not found"));
            }

            var result = await userManager.CheckPasswordAsync(user!, dto.Password);

            if (!result)
            {
                return Results.BadRequest(Response<string>.Failure("Invalid password"));
            }

            var token = tokenService.GenerateToken(user.Id, user.UserName!);
            return Results.Ok(Response<string>.Success(token, "Login successful"));
        });

        group.MapGet("/me", async (HttpContext context, UserManager<AppUser> UserManager) =>
        {
            var currentLoggedInUserId = context.User.GetUserId()!;
            var currentLoggedInUser = await UserManager.Users.SingleOrDefaultAsync(x => x.Id == currentLoggedInUserId.ToString());
            return Results.Ok(Response<AppUser>.Success(currentLoggedInUser!, "User found successfully"));
        }).RequireAuthorization();

        return group;
    }
}
