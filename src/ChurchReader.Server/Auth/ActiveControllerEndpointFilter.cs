namespace ChurchReader.Server.Auth;

public sealed class ActiveControllerEndpointFilter(ControllerLockService lockService) : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var (controllerId, _) = AdminAuthService.ExtractController(context.HttpContext.User);
        if (string.IsNullOrEmpty(controllerId))
        {
            return Results.Unauthorized();
        }

        var (isActive, state) = await lockService.CheckActiveControllerAsync(
            controllerId,
            context.HttpContext.RequestAborted);

        if (!isActive)
        {
            return Results.Conflict(new
            {
                error = "Another admin currently holds active control. Press 'Take Over Control' first.",
                activeControllerId = state.ActiveControllerId,
                activeControllerName = state.ActiveControllerName
            });
        }

        return await next(context);
    }
}
