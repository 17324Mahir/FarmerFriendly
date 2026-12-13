using HarvestBridge.BLL.Services.Identity;
using HarvestBridge.DAL.Model;

namespace HarvestBridge.Http;

public static class ParticipantResourcePolicy
{
    public const string Name = "ParticipantResource";

    public static IServiceCollection AddParticipantResourceAuthorization(this IServiceCollection services)
    {
        services.AddAuthorization(options => options.AddPolicy(Name, policy => policy.RequireAuthenticatedUser()
            .RequireAssertion(context => context.Resource is ParticipantResource resource &&
                resource.Allows(CurrentActor.From(context.User)))));
        return services;
    }
}
