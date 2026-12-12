using System.Text;
using System.Threading.RateLimiting;
using Amazon.Runtime;
using Amazon.S3;
using Amber.Application.Blobs.BackgroundJobs;
using Amber.Application.Blobs.Commands;
using Amber.Application.Blobs.Commands.CompleteBlobUpload;
using Amber.Application.Blobs.Commands.StartBlobUpload;
using Amber.Application.Blobs.Configurations;
using Amber.Application.Blobs.Services;
using Amber.Application.Services;
using Amber.Application.Sync.BackgroundJobs;
using Amber.Application.Sync.Commands;
using Amber.Application.Users.BackgroundJobs;
using Amber.Application.Users.Commands;
using Amber.Application.Users.Commands.RefreshUserSession;
using Amber.Application.Users.Queries.GetUserByUsername;
using Amber.Domain.Common.Interfaces;
using Amber.Domain.Sync.Configurations;
using Amber.Domain.Users.Configurations;
using Amber.Domain.Users.ValueObjects;
using Amber.Infrastructure.Blobs.Configurations;
using Amber.Infrastructure.Database;
using Amber.Infrastructure.Users.Configurations;
using Amber.WebApi;
using Amber.WebApi.Configurations;
using Amber.WebApi.Exceptions;
using Amber.WebApi.Extensions;
using Amber.WebApi.Middlewares;
using Amber.WebApi.Users;
using Asp.Versioning;
using Asp.Versioning.ApiExplorer;
using AsyncKeyedLock;
using EntityFramework.Exceptions.PostgreSQL;
using Google.Protobuf;
using Grafana.OpenTelemetry;
using Lettermint;
using LiteBus.Commands;
using LiteBus.Extensions.Microsoft.DependencyInjection;
using LiteBus.Messaging;
using LiteBus.Queries;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Npgsql;
using MinDataRate = Microsoft.AspNetCore.Server.Kestrel.Core.MinDataRate;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = Constants.Limits.MaxRequestBodyBytes;
    options.Limits.MinRequestBodyDataRate = new MinDataRate(
        Constants.Limits.MinRequestBodyBytesPerSecond,
        Constants.Limits.MinRequestBodyDataRateGracePeriod
    );
});

// Add services to the container.

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.AddSecurityDefinition(
        "Bearer",
        new OpenApiSecurityScheme
        {
            Name = "Authorization",
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            In = ParameterLocation.Header,
            Description = "Enter the JWT token returned by the sign-in/sign-up endpoints.",
        }
    );
    options.AddSecurityRequirement(document => new OpenApiSecurityRequirement
    {
        [new OpenApiSecuritySchemeReference("Bearer", document, null)] = [],
    });
});
builder.Services.AddControllers();

// The app runs behind Caddy, so the client IP must be read from X-Forwarded-For; otherwise every
// request appears to come from the proxy and all users share a single rate-limit partition.
// Trusting any proxy is safe because the API port is only reachable inside the Docker network.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddRateLimiter(opts =>
{
    static RateLimitPartition<string> CreateRateLimitPartitionFromConfiguration(
        HttpContext context,
        RateLimiterConfiguration configuration
    )
    {
        var options = new TokenBucketRateLimiterOptions
        {
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            QueueLimit = configuration.QueueLimit,

            AutoReplenishment = true,
            TokenLimit = configuration.TokenLimit,
            TokensPerPeriod = configuration.TokensPerPeriod,
            ReplenishmentPeriod = TimeSpan.FromSeconds(configuration.ReplenishmentPeriodInSeconds),
        };

        return RateLimitPartition.GetTokenBucketLimiter(
            partitionKey: context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => options
        );
    }
    ;

    opts.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
    {
        var configuration = builder
            .Configuration.GetSection("GlobalRateLimiterConfiguration")
            .Get<RateLimiterConfiguration>()!;

        return CreateRateLimitPartitionFromConfiguration(context, configuration);
    });

    opts.AddPolicy(Constants.Policies.AuthRateLimitingPolicyName, context =>
    {
        var configuration = builder
            .Configuration.GetSection("AuthRateLimiterConfiguration")
            .Get<RateLimiterConfiguration>()!;

        return CreateRateLimitPartitionFromConfiguration(context, configuration);
    });

    opts.AddPolicy(Constants.Policies.SessionRateLimitingPolicyName, context =>
    {
        var configuration = builder
            .Configuration.GetSection("SessionRateLimiterConfiguration")
            .Get<RateLimiterConfiguration>()!;

        return CreateRateLimitPartitionFromConfiguration(context, configuration);
    });

    opts.OnRejected = async (context, ct) =>
    {
        context.HttpContext.Response.StatusCode = 429;
        await context.HttpContext.Response.WriteAsJsonAsync(
            new ProblemDetails { Detail = "Too many requests. Please try again later." },
            ct
        );
    };
});

if (builder.Environment.IsDevelopment())
{
    builder.Logging.AddSimpleConsole(options =>
    {
        options.TimestampFormat = "[yyyy-MM-ddTHH:mm:ssZ] ";
        options.UseUtcTimestamp = false;
    });
}
else
{
    builder
        .Services.AddOpenTelemetry()
        .WithTracing(c => c.UseGrafana())
        .WithMetrics(c => c.UseGrafana().AddMeter(SyncStorageMetricsJob.MeterName));

    builder.Logging.AddOpenTelemetry(o => o.UseGrafana());
}

var jwtConfiguration = builder.Configuration.GetSection("Jwt").Get<JwtConfiguration>()!;
builder.Services.AddSingleton(jwtConfiguration);

var googleAuthConfiguration = builder
    .Configuration.GetSection("GoogleAuth")
    .Get<GoogleAuthConfiguration>()!;
builder.Services.AddSingleton(googleAuthConfiguration);

builder
    .Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.EventsType = typeof(JwtAuthEvents);
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = jwtConfiguration.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtConfiguration.Audience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(
                Encoding.UTF8.GetBytes(jwtConfiguration.SecretKey)
            ),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero,
        };
    });

builder.Services.AddDbContextPool<AmberContext>(options =>
{
    var connectionString = new NpgsqlConnectionStringBuilder(
        builder.Configuration.GetConnectionString("Database")
    );
    // A backstop: PostgreSQL rolls back a transaction left waiting this long and frees its
    // connection, so a hung call inside one can't hold a pooled connection and the rows it locked.
    connectionString.Options =
        $"{connectionString.Options} -c idle_in_transaction_session_timeout=2min".Trim();
    options.UseNpgsql(connectionString.ConnectionString);
    // Better exceptions: https://www.nuget.org/packages/EntityFrameworkCore.Exceptions.PostgreSQL
    options.UseExceptionProcessor();
});

builder.Services.AddAllImplementationsForInterface(typeof(IRepository));
builder.Services.AddAllImplementationsForInterface(typeof(IDomainService));
builder.Services.AddAllImplementationsForInterface(typeof(IApplicationService));

builder.Services.AddScoped<JwtAuthEvents>();
builder.Services.AddScoped<JwtTokenService>();
builder.Services.AddSingleton<AsyncKeyedLocker<Username>>();

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHostedService<InactiveUserCleanupJob>();
builder.Services.AddHostedService<SyncStorageMetricsJob>();
builder.Services.AddHostedService<BlobCleanupJob>();

builder.Services.AddExceptionHandler<DefaultExceptionHandler<InvalidOperationException>>();
builder.Services.AddExceptionHandler<DefaultExceptionHandler<UnauthorizedException>>();
builder.Services.AddExceptionHandler<DefaultExceptionHandler<InsufficientStorageException>>();
builder.Services.AddExceptionHandler<DefaultExceptionHandler<BadHttpRequestException>>();
builder.Services.AddExceptionHandler<DefaultExceptionHandler<InvalidRefreshTokenException>>();
builder.Services.AddExceptionHandler<DefaultExceptionHandler<ConcurrentRefreshException>>();
builder.Services.AddExceptionHandler<DefaultExceptionHandler<ClientUpgradeRequiredException>>();
builder.Services.AddExceptionHandler<DefaultExceptionHandler<InvalidProtocolBufferException>>();
builder.Services.AddExceptionHandler<DefaultExceptionHandler<BlobNotFoundException>>();
builder.Services.AddExceptionHandler<DefaultExceptionHandler<UserNotFoundException>>();
builder.Services.AddExceptionHandler<DefaultExceptionHandler<BlobUsageLimitExceededException>>();
builder.Services.AddExceptionHandler<DefaultExceptionHandler<BlobTooLargeException>>();
builder.Services.AddExceptionHandler<DefaultExceptionHandler<BlobUploadConflictException>>();
builder.Services.AddExceptionHandler<DefaultExceptionHandler<BlobUploadIncompleteException>>();
builder.Services.AddExceptionHandler<DefaultExceptionHandler<BlobUploadExpiredException>>();
builder.Services.AddExceptionHandler<DefaultExceptionHandler<BlobUploadCompletingException>>();
builder.Services.AddExceptionHandler<DefaultExceptionHandler<BlobStorageUnavailableException>>();

var syncConfigurations = builder
    .Configuration.GetSection("SyncConfigurations")
    .Get<SyncConfiguration>()!;
builder.Services.AddSingleton(syncConfigurations);

var blobConfiguration = builder
    .Configuration.GetSection("SyncConfigurations:Blobs")
    .Get<BlobConfiguration>()!;
builder.Services.AddSingleton(blobConfiguration);

var objectStorageConfiguration = builder
    .Configuration.GetSection("ObjectStorage")
    .Get<ObjectStorageConfiguration>()!;
builder.Services.AddSingleton(objectStorageConfiguration);

// One client for the app's lifetime: it pools connections and is thread-safe.
builder.Services.AddSingleton<IAmazonS3>(_ => new AmazonS3Client(
    new BasicAWSCredentials(
        objectStorageConfiguration.AccessKey,
        objectStorageConfiguration.SecretKey
    ),
    new AmazonS3Config
    {
        ServiceURL = objectStorageConfiguration.ServiceUrl,
        AuthenticationRegion = objectStorageConfiguration.Region,
        ForcePathStyle = objectStorageConfiguration.ForcePathStyle,
        // Non-AWS providers reject the SDK's default checksum headers, presigned part uploads included.
        RequestChecksumCalculation = RequestChecksumCalculation.WHEN_REQUIRED,
        ResponseChecksumValidation = ResponseChecksumValidation.WHEN_REQUIRED,
        Timeout = TimeSpan.FromSeconds(objectStorageConfiguration.RequestTimeoutInSeconds),
        MaxErrorRetry = objectStorageConfiguration.MaxRetries,
    }
));

var userSessionConfiguration = builder
    .Configuration.GetSection("UserSessions")
    .Get<UserSessionConfiguration>()!;
builder.Services.AddSingleton(userSessionConfiguration);

builder.Services.AddProblemDetails();
builder
    .Services.AddApiVersioning(options =>
    {
        options.DefaultApiVersion = new ApiVersion(1, 0);
        options.ApiVersionReader = new UrlSegmentApiVersionReader();
    })
    .AddMvc()
    .AddApiExplorer(options =>
    {
        options.GroupNameFormat = "'v'VVV";
        options.SubstituteApiVersionInUrl = true;
    });
builder.Services.ConfigureOptions<ConfigureSwaggerOptions>();

builder.Services.AddLiteBus(liteBus =>
{
    var appAssembly = typeof(GetUserByUsernameQuery).Assembly;
    liteBus.AddMessaging(_ => { });
    liteBus.AddCommands(commands => commands.RegisterFromAssembly(appAssembly));
    liteBus.AddQueries(queries => queries.RegisterFromAssembly(appAssembly));
});

builder.Services.AddLettermint(options =>
{
    options.ApiKey = builder.Configuration["Lettermint:ApiKey"]!;

    if (builder.Environment.IsDevelopment())
    {
        // NOTE: add your email for local development.
        options.EmailWhitelist = ["test@amberapp.dev"];
    }
});

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AmberContext>();
    if (db.Database.ProviderName == "Microsoft.EntityFrameworkCore.Sqlite")
    {
        await db.Database.EnsureCreatedAsync();
    }
    else
    {
        await db.Database.MigrateAsync();
    }
}

// Configure the HTTP request pipeline.

app.UseForwardedHeaders();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        var descriptionProvider = app.Services.GetRequiredService<IApiVersionDescriptionProvider>();
        foreach (var description in descriptionProvider.ApiVersionDescriptions)
        {
            options.SwaggerEndpoint(
                $"/swagger/{description.GroupName}/swagger.json",
                description.GroupName.ToUpperInvariant()
            );
        }
    });
}
else
{
    app.UseHsts();
}

app.UseHttpsRedirection();

app.UseRateLimiter();

app.UseAuthentication();
app.UseAuthorization();

app.UseExceptionHandler();
app.MapControllers();

app.Run();
