namespace Defra.Cdp.Backend.Api.Services.Create;

public static class CreateResourceExtensions
{
    public static void AddCreateResources(this IServiceCollection service)
    {
        service.AddSingleton<ICreateResourceWorkflowService, CreateResourceWorkflowService>();
        service.AddSingleton<IResourceRequestService, ResourceRequestService>();
        service.AddSingleton<ICreateResourceValidator, CreateResourceValidator>();
        service.AddSingleton<IEntityResourceService, EntityResourceService>();
    } 
}