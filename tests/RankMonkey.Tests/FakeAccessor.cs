using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using RankMonkey.Web.Services;

namespace RankMonkey.Tests;

/// <summary>An HTTP context for a given device and (optionally) signed-in user, to build a <see cref="Visitor"/>.</summary>
public class FakeAccessor : IHttpContextAccessor
{
    public FakeAccessor(string device, string? user)
    {
        var context = new DefaultHttpContext();
        context.Items["rm_device"] = device;
        if (user is not null)
            context.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, user)], "test"));
        HttpContext = context;
    }

    public HttpContext? HttpContext { get; set; }
}
