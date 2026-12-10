using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using SmartPantry.OpenFoodFacts;
using SmartPantry.ExternalProductCatalog;
using SmartPantry.RateLimiting;
using SmartPantry.Security;
using SmartPantry.Workers;
using Volo.Abp.BackgroundWorkers;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Cors;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.AspNetCore.Extensions.DependencyInjection;
using OpenIddict.Validation.AspNetCore;
using OpenIddict.Server.AspNetCore;
using SmartPantry.EntityFrameworkCore;
using SmartPantry.MultiTenancy;
using SmartPantry.HealthChecks;
using Microsoft.OpenApi;
using Volo.Abp;
using Volo.Abp.Studio;
using Volo.Abp.Account;
using Volo.Abp.Account.Web;
using Volo.Abp.AspNetCore.MultiTenancy;
using Volo.Abp.AspNetCore.Mvc;
using Volo.Abp.AspNetCore.Security;
using Volo.Abp.Autofac;
using Volo.Abp.Localization;
using Volo.Abp.Modularity;
using Volo.Abp.UI.Navigation.Urls;
using Volo.Abp.VirtualFileSystem;
using Volo.Abp.AspNetCore.Mvc.UI.Bundling;
using Volo.Abp.AspNetCore.Mvc.UI.Theme.Shared;
using Volo.Abp.AspNetCore.Mvc.UI.Theme.LeptonXLite;
using Volo.Abp.AspNetCore.Mvc.UI.Theme.LeptonXLite.Bundling;
using Microsoft.AspNetCore.Hosting;
using Volo.Abp.AspNetCore.Serilog;
using Volo.Abp.Identity;
using Volo.Abp.OpenIddict;
using Volo.Abp.Swashbuckle;
using Volo.Abp.Studio.Client.AspNetCore;
using Volo.Abp.Security.Claims;

namespace SmartPantry;

[DependsOn(
    typeof(SmartPantryHttpApiModule),
    typeof(AbpStudioClientAspNetCoreModule),
    typeof(AbpAspNetCoreMvcUiLeptonXLiteThemeModule),
    typeof(AbpAutofacModule),
    typeof(AbpAspNetCoreMultiTenancyModule),
    typeof(SmartPantryApplicationModule),
    typeof(SmartPantryEntityFrameworkCoreModule),
    typeof(AbpAccountWebOpenIddictModule),
    typeof(AbpSwashbuckleModule),
    typeof(AbpAspNetCoreSerilogModule)
    )]
public class SmartPantryHttpApiHostModule : AbpModule
{
    private const long MaxResponseContentBufferBytes = 2 * 1024 * 1024;

    public override void PreConfigureServices(ServiceConfigurationContext context)
    {
        var hostingEnvironment = context.Services.GetHostingEnvironment();
        var configuration = context.Services.GetConfiguration();

        PreConfigure<OpenIddictBuilder>(builder =>
        {
            builder.AddValidation(options =>
            {
                options.AddAudiences("SmartPantry");
                options.UseLocalServer();
                options.UseAspNetCore();
            });
        });

        if (!hostingEnvironment.IsDevelopment())
        {
            var certificatePassPhrase = configuration["AuthServer:CertificatePassPhrase"];
            if (string.IsNullOrWhiteSpace(certificatePassPhrase))
            {
                throw new InvalidOperationException(
                    "AuthServer:CertificatePassPhrase must be configured via environment variables or a secret store in non-development environments.");
            }

            PreConfigure<AbpOpenIddictAspNetCoreOptions>(options =>
            {
                options.AddDevelopmentEncryptionAndSigningCertificate = false;
            });

            PreConfigure<OpenIddictServerBuilder>(serverBuilder =>
            {
                serverBuilder.AddProductionEncryptionAndSigningCertificate("openiddict.pfx", certificatePassPhrase);
                serverBuilder.SetIssuer(new Uri(configuration["AuthServer:Authority"]!));
            });
        }
    }

    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        var configuration = context.Services.GetConfiguration();
        var hostingEnvironment = context.Services.GetHostingEnvironment();

        if (hostingEnvironment.IsDevelopment() && !configuration.GetValue<bool>("App:DisablePII"))
        {
            Microsoft.IdentityModel.Logging.IdentityModelEventSource.ShowPII = true;
        }

        if (!configuration.GetValue<bool>("AuthServer:RequireHttpsMetadata"))
        {
            Configure<OpenIddictServerAspNetCoreOptions>(options =>
            {
                options.DisableTransportSecurityRequirement = true;
            });

            Configure<ForwardedHeadersOptions>(options =>
            {
                options.ForwardedHeaders = ForwardedHeaders.XForwardedProto;
                if (configuration.GetValue<bool>("App:TrustAllForwardedHeaders"))
                {
                    options.KnownIPNetworks.Clear();
                    options.KnownProxies.Clear();
                }
            });
        }

        Configure<AbpSecurityHeadersOptions>(options =>
        {
            options.UseContentSecurityPolicyHeader = false;
            options.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
            options.Headers["Permissions-Policy"] = "camera=(), microphone=(), geolocation=()";
        });

        if (hostingEnvironment.IsDevelopment())
        {
            context.Services.AddRazorPages()
                .AddRazorRuntimeCompilation();
        }

        ConfigureStudio(hostingEnvironment);
        ConfigureAuthentication(context);
        ConfigureUrls(configuration);
        ConfigureBundles(hostingEnvironment);
        ConfigureConventionalControllers();
        ConfigureHealthChecks(context);
        ConfigureSwagger(context, configuration);
        ConfigureVirtualFileSystem(context);
        ConfigureCors(context, configuration);
        ConfigureOpenFoodFacts(context, configuration);
        ConfigureRateLimiting(context, configuration);
    }

    private void ConfigureStudio(IHostEnvironment hostingEnvironment)
    {
        if (hostingEnvironment.IsProduction())
        {
            Configure<AbpStudioClientOptions>(options =>
            {
                options.IsLinkEnabled = false;
            });
        }
    }

    private void ConfigureAuthentication(ServiceConfigurationContext context)
    {
        context.Services.ForwardIdentityAuthenticationForBearer(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
        context.Services.Configure<AbpClaimsPrincipalFactoryOptions>(options =>
        {
            options.IsDynamicClaimsEnabled = true;
        });
    }

    private void ConfigureUrls(IConfiguration configuration)
    {
        Configure<AppUrlOptions>(options =>
        {
            options.Applications["MVC"].RootUrl = configuration["App:SelfUrl"];
            options.Applications["Angular"].RootUrl = configuration["App:AngularUrl"];
            options.Applications["Angular"].Urls[AccountUrlNames.PasswordReset] = "account/reset-password";
            options.RedirectAllowedUrls.AddRange(
                configuration["App:RedirectAllowedUrls"]?
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                ?? Array.Empty<string>());
        });
    }

    private void ConfigureBundles(IHostEnvironment hostingEnvironment)
    {
        Configure<AbpBundlingOptions>(options =>
        {
            options.StyleBundles.Configure(
                LeptonXLiteThemeBundles.Styles.Global,
                bundle =>
                {
                    bundle.AddFiles("/global-styles.css");
                }
            );

            options.ScriptBundles.Configure(
                LeptonXLiteThemeBundles.Scripts.Global,
                bundle =>
                {
                    bundle.AddFiles("/global-scripts.js");
                    if (hostingEnvironment.IsDevelopment())
                    {
                        bundle.AddFiles("/dev-login-helper.js");
                    }
                }
            );
        });
    }


    private void ConfigureVirtualFileSystem(ServiceConfigurationContext context)
    {
        var hostingEnvironment = context.Services.GetHostingEnvironment();

        if (hostingEnvironment.IsDevelopment())
        {
            Configure<AbpVirtualFileSystemOptions>(options =>
            {
                options.FileSets.ReplaceEmbeddedByPhysical<SmartPantryDomainSharedModule>(Path.Combine(hostingEnvironment.ContentRootPath, $"..{Path.DirectorySeparatorChar}SmartPantry.Domain.Shared"));
                options.FileSets.ReplaceEmbeddedByPhysical<SmartPantryDomainModule>(Path.Combine(hostingEnvironment.ContentRootPath, $"..{Path.DirectorySeparatorChar}SmartPantry.Domain"));
                options.FileSets.ReplaceEmbeddedByPhysical<SmartPantryApplicationContractsModule>(Path.Combine(hostingEnvironment.ContentRootPath, $"..{Path.DirectorySeparatorChar}SmartPantry.Application.Contracts"));
                options.FileSets.ReplaceEmbeddedByPhysical<SmartPantryApplicationModule>(Path.Combine(hostingEnvironment.ContentRootPath, $"..{Path.DirectorySeparatorChar}SmartPantry.Application"));
            });
        }
    }

    private void ConfigureConventionalControllers()
    {
        Configure<AbpAspNetCoreMvcOptions>(options =>
        {
            options.ConventionalControllers.Create(typeof(SmartPantryApplicationModule).Assembly);
        });
    }

    private static void ConfigureSwagger(ServiceConfigurationContext context, IConfiguration configuration)
    {
        context.Services.AddAbpSwaggerGenWithOidc(
            configuration["AuthServer:Authority"]!,
            ["SmartPantry"],
            [AbpSwaggerOidcFlows.AuthorizationCode],
            null,
            options =>
            {
                options.SwaggerDoc("v1", new OpenApiInfo { Title = "SmartPantry API", Version = "v1" });
                options.DocInclusionPredicate((docName, description) => true);
                options.CustomSchemaIds(type => type.FullName);
                options.OperationFilter<ExternalCatalogRateLimitSwaggerOperationFilter>();

                options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http,
                    Scheme = "bearer",
                    BearerFormat = "JWT",
                    Description = "Pegar el access token (sin el prefijo 'Bearer ')."
                });

                options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
                {
                    [new OpenApiSecuritySchemeReference("Bearer", document)] = []
                });
            });
    }

    private void ConfigureCors(ServiceConfigurationContext context, IConfiguration configuration)
    {
        context.Services.AddCors(options =>
        {
            options.AddDefaultPolicy(builder =>
            {
                builder
                    .WithOrigins(
                        configuration["App:CorsOrigins"]?
                            .Split(",", StringSplitOptions.RemoveEmptyEntries)
                            .Select(o => o.Trim().RemovePostFix("/"))
                            .ToArray() ?? Array.Empty<string>()
                    )
                    .WithAbpExposedHeaders()
                    .WithExposedHeaders("Retry-After")
                    .SetIsOriginAllowedToAllowWildcardSubdomains()
                    .AllowAnyHeader()
                    .AllowAnyMethod()
                    .AllowCredentials();
            });
        });
    }

    private void ConfigureHealthChecks(ServiceConfigurationContext context)
    {
        context.Services.AddSmartPantryHealthChecks();
    }


    public override void OnApplicationInitialization(ApplicationInitializationContext context)
    {
        var app = context.GetApplicationBuilder();
        var env = context.GetEnvironment();

        app.UseForwardedHeaders();

        if (env.IsDevelopment())
        {
            app.UseDeveloperExceptionPage();
        }

        app.UseAbpRequestLocalization();

        if (!env.IsDevelopment())
        {
            app.UseHsts();
            app.UseHttpsRedirection();
            app.UseErrorPage();
        }

        app.UseRouting();
        app.UseAbpSecurityHeaders();

        if (!env.IsDevelopment())
        {
            app.Use(async (httpContext, next) =>
            {
                if (httpContext.Request.Path.Equals("/dev-login-helper.js", StringComparison.OrdinalIgnoreCase))
                {
                    httpContext.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }

                await next();
            });
        }

        app.MapAbpStaticAssets();
        app.UseAbpStudioLink();
        app.UseCors();
        app.UseAuthentication();
        app.UseAbpOpenIddictValidation();

#pragma warning disable CS0162
        if (MultiTenancyConsts.IsEnabled)
        {
            app.UseMultiTenancy();
        }
#pragma warning restore CS0162

        app.UseUnitOfWork();
        app.UseMiddleware<ActiveUserValidationMiddleware>();
        app.UseDynamicClaims();
        app.UseAuthorization();
        app.UseRateLimiter();

        var configuration = context.ServiceProvider.GetRequiredService<IConfiguration>();
        if (env.IsDevelopment() || configuration.GetValue<bool>("App:EnableSwagger"))
        {
            app.UseSwagger();
            app.UseAbpSwaggerUI(options =>
            {
                options.SwaggerEndpoint("/swagger/v1/swagger.json", "SmartPantry API");
                options.OAuthClientId(configuration["AuthServer:SwaggerClientId"]);
            });
        }
        app.UseAuditing();
        app.UseAbpSerilogEnrichers();
        app.UseConfiguredEndpoints();
    }

    private void ConfigureOpenFoodFacts(ServiceConfigurationContext context, IConfiguration configuration)
    {
        context.Services
            .AddOptions<OpenFoodFactsOptions>()
            .Bind(configuration.GetSection("OpenFoodFacts"))
            .Validate(
                options => OpenFoodFactsOptions.IsValidAbsoluteHttpUri(options.BaseUrl),
                "OpenFoodFacts:BaseUrl must be a valid absolute HTTP(S) URI.")
            .Validate(
                options => OpenFoodFactsOptions.IsValidAbsoluteHttpUri(options.SearchBaseUrl),
                "OpenFoodFacts:SearchBaseUrl must be a valid absolute HTTP(S) URI.")
            .Validate(
                options => !string.IsNullOrWhiteSpace(options.UserAgent),
                "OpenFoodFacts:UserAgent must not be empty.")
            .Validate(
                options => options.TimeoutSeconds > 0,
                "OpenFoodFacts:TimeoutSeconds must be greater than 0.")
            .ValidateOnStart();

        context.Services.AddHttpClient<IExternalProductCatalogClient, OpenFoodFactsProductCatalogClient>((serviceProvider, client) =>
        {
            var options = serviceProvider
                .GetRequiredService<Microsoft.Extensions.Options.IOptions<OpenFoodFactsOptions>>()
                .Value;
            var baseUrl = options.BaseUrl.Trim();
            if (!baseUrl.EndsWith('/'))
            {
                baseUrl += "/";
            }

            client.BaseAddress = new Uri(baseUrl);
            client.DefaultRequestHeaders.Accept.Clear();
            client.DefaultRequestHeaders.Accept.Add(
                new System.Net.Http.Headers.MediaTypeWithQualityHeaderValue("application/json"));
            client.DefaultRequestHeaders.UserAgent.Clear();
            client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", options.UserAgent.Trim());
            client.Timeout = TimeSpan.FromSeconds(options.TimeoutSeconds);
            client.MaxResponseContentBufferSize = MaxResponseContentBufferBytes;
        });
    }

    private void ConfigureRateLimiting(ServiceConfigurationContext context, IConfiguration configuration)
    {
        var rateLimitSection = configuration.GetSection(ExternalCatalogRateLimitOptions.SectionName);
        context.Services
            .AddOptions<ExternalCatalogRateLimitOptions>()
            .Bind(rateLimitSection)
            .Validate(o => o.BarcodePermitLimit > 0, "RateLimiting:ExternalCatalog:BarcodePermitLimit must be > 0.")
            .Validate(o => o.TextSearchPermitLimit > 0, "RateLimiting:ExternalCatalog:TextSearchPermitLimit must be > 0.")
            .Validate(o => o.GlobalBarcodePermitLimit > 0, "RateLimiting:ExternalCatalog:GlobalBarcodePermitLimit must be > 0.")
            .Validate(o => o.GlobalTextSearchPermitLimit > 0, "RateLimiting:ExternalCatalog:GlobalTextSearchPermitLimit must be > 0.")
            .Validate(o => o.WindowSeconds > 0, "RateLimiting:ExternalCatalog:WindowSeconds must be > 0.")
            .Validate(o => o.SegmentsPerWindow >= 1 && o.SegmentsPerWindow <= 60, "RateLimiting:ExternalCatalog:SegmentsPerWindow must be between 1 and 60.")
            .ValidateOnStart();

        var rateLimitOptions = rateLimitSection.Get<ExternalCatalogRateLimitOptions>()
            ?? new ExternalCatalogRateLimitOptions();

        Serilog.Log.Information(
            "ExternalCatalog RateLimiting configured: PerUser(Barcode={BarcodePermitLimit}, TextSearch={TextSearchPermitLimit}), Global(Barcode={GlobalBarcodePermitLimit}, TextSearch={GlobalTextSearchPermitLimit}), WindowSeconds={WindowSeconds}, Segments={SegmentsPerWindow}.",
            rateLimitOptions.BarcodePermitLimit,
            rateLimitOptions.TextSearchPermitLimit,
            rateLimitOptions.GlobalBarcodePermitLimit,
            rateLimitOptions.GlobalTextSearchPermitLimit,
            rateLimitOptions.WindowSeconds,
            rateLimitOptions.SegmentsPerWindow);

        context.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = ExternalCatalogRateLimitPolicy.WriteRejectedResponseAsync;
            options.GlobalLimiter = ExternalCatalogRateLimitPolicy.CreateGlobalExternalCatalogLimiter(rateLimitOptions);

            options.AddPolicy(
                ExternalCatalogRateLimitConsts.PolicyName,
                httpContext => ExternalCatalogRateLimitPolicy.ResolvePartition(httpContext, rateLimitOptions));
        });
    }

    public override async Task OnApplicationInitializationAsync(ApplicationInitializationContext context)
    {
        await base.OnApplicationInitializationAsync(context);
        await context.AddBackgroundWorkerAsync<ExpirationWarningWorker>();
    }
}
