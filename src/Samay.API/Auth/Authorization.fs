
namespace Samay.API.Auth

open System.Threading.Tasks
open Microsoft.AspNetCore.Http
open Microsoft.Extensions.DependencyInjection
open System.Security.Claims

module Authorization =

    let requireRole (role: string) (next: HttpFunc) (ctx: HttpContext) =
        task {
            if ctx.User.Identity.IsAuthenticated && ctx.User.IsInRole(role) then
                return! next ctx
            else
                ctx.Response.StatusCode <- 403 // Forbidden
                return! ctx.Response.WriteAsync("Forbidden")
        }

