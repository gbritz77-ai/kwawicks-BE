using Amazon;
using Amazon.CognitoIdentityProvider;
using Amazon.DynamoDBv2;
using Amazon.S3;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;
using KwaWicks.Api.Extensions;
using KwaWicks.Application.Interfaces;
using KwaWicks.Application.Services;
using KwaWicks.Application.DTOs;
using KwaWicks.Infrastructure.DynamoDB;
using KwaWicks.Infrastructure.S3;
using KwaWicks.Infrastructure.Pdf;
using KwaWicks.Infrastructure.WhatsApp;
using KwaWicks.Infrastructure.Services;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();

// -------------------- CORS --------------------
const string UiCors = "UiCors";

builder.Services.AddCors(options =>
{
    options.AddPolicy(UiCors, policy =>
    {
        policy.WithOrigins(
                "http://localhost:5173",
                "http://127.0.0.1:5173",
                "http://localhost:5174",
                "http://127.0.0.1:5174",
                "https://main.d137tsnrxezsdg.amplifyapp.com"
            )
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

// -------------------- Swagger --------------------
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "KwaWicks API", Version = "v1" });

    c.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
        In = ParameterLocation.Header,
        Description = "JWT Authorization header using the Bearer scheme."
    });

    c.AddSecurityRequirement(new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecurityScheme
            {
                Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" }
            },
            Array.Empty<string>()
        }
    });
});

// -------------------- AWS --------------------
var awsRegion = builder.Configuration["Aws:Region"] ?? "af-south-1";

var tableName = builder.Configuration["Aws:DynamoTableName"]
               ?? Environment.GetEnvironmentVariable("AWS_DYNAMO_TABLE_NAME")
               ?? "kwawicks";

builder.Services.AddSingleton<IAmazonDynamoDB>(_ =>
    new AmazonDynamoDBClient(RegionEndpoint.GetBySystemName(awsRegion))
);

builder.Services.AddSingleton<IAmazonS3>(_ =>
    new AmazonS3Client(RegionEndpoint.GetBySystemName(awsRegion))
);

// Repositories (single-table PK/SK pattern). Branch users are routed to their own table.
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped(sp => new TableNameProvider(sp.GetRequiredService<IHttpContextAccessor>(), tableName));
builder.Services.AddScoped<ISpeciesRepository>(sp =>
    new SpeciesRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<IClientRepository>(sp =>
    new ClientRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<IInvoiceRepository>(sp =>
    new InvoiceRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<IDeliveryOrderRepository>(sp =>
    new DeliveryOrderRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<IHubTaskRepository>(sp =>
    new HubTaskRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<ISupplierRepository>(sp =>
    new SupplierRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<IProcurementOrderRepository>(sp =>
    new ProcurementOrderRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<IInboundShipmentRepository>(sp =>
    new InboundShipmentRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<ICollectionRequestRepository>(sp =>
    new CollectionRequestRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<IDeliveryRunRepository>(sp =>
    new DeliveryRunRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<IStaffMemberRepository>(sp =>
    new StaffMemberRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<IPettyCashRepository>(sp =>
    new PettyCashRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<IClientCreditRepository>(sp =>
    new ClientCreditRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<IHubRequestRepository>(sp =>
    new HubRequestRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<ISettingsRepository>(sp =>
    new SettingsRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<ISlaughterRepository>(sp =>
    new SlaughterRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<ICostAverageRepository>(sp =>
    new CostAverageRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<IOtpRepository>(sp =>
    new OtpRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<IBankStatementRepository>(sp =>
    new BankStatementRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<IBankTransactionRepository>(sp =>
    new BankTransactionRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<IDriverStockAllocationRepository>(sp =>
    new DriverStockAllocationRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<IStockLossRepository>(sp =>
    new StockLossRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<IVehicleTrackingRepository>(sp =>
    new VehicleTrackingRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<IVehicleRepository>(sp =>
    new VehicleRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<ISiteRepository>(sp =>
    new SiteRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<IDipTankRepository>(sp =>
    new DipTankRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

builder.Services.AddScoped<IFuelRepository>(sp =>
    new FuelRepository(sp.GetRequiredService<IAmazonDynamoDB>(), sp.GetRequiredService<TableNameProvider>().Name));

// Services
builder.Services.AddScoped<SpeciesService>();
builder.Services.AddScoped<IClientService, ClientService>();
builder.Services.AddScoped<IDeliveryOrderService, DeliveryOrderService>();

var receiptsBucket = builder.Configuration["Aws:S3:ReceiptsBucket"] ?? "kwawicks-receipts";
builder.Services.AddSingleton<IS3Service>(sp =>
    new S3Service(sp.GetRequiredService<IAmazonS3>(), receiptsBucket));

builder.Services.AddScoped<IInvoiceService, InvoiceService>();
builder.Services.AddScoped<IReportService, ReportService>();
builder.Services.AddScoped<ISupplierService, SupplierService>();
builder.Services.AddScoped<IProcurementOrderService, ProcurementOrderService>();
builder.Services.AddScoped<IInboundShipmentService, InboundShipmentService>();
builder.Services.AddScoped<ICollectionRequestService, CollectionRequestService>();
builder.Services.AddScoped<IDeliveryRunService, DeliveryRunService>();
builder.Services.AddScoped<IStaffMemberService, StaffMemberService>();
builder.Services.AddScoped<VehicleService>();
builder.Services.AddScoped<SiteService>();
builder.Services.AddScoped<DipTankService>();
builder.Services.AddScoped<FuelService>(sp => new FuelService(
    sp.GetRequiredService<IFuelRepository>(),
    sp.GetRequiredService<IVehicleRepository>(),
    sp.GetRequiredService<IDipTankRepository>(),
    sp.GetRequiredService<ISiteRepository>(),
    sp.GetRequiredService<IS3Service>()));
builder.Services.AddScoped<IClientCreditService>(sp =>
    new ClientCreditService(
        sp.GetRequiredService<IClientCreditRepository>(),
        sp.GetRequiredService<IClientRepository>(),
        sp.GetRequiredService<IS3Service>()));
builder.Services.AddScoped<IHubRequestService>(sp =>
    new HubRequestService(
        sp.GetRequiredService<IHubRequestRepository>(),
        sp.GetRequiredService<IWhatsAppService>(),
        sp.GetRequiredService<ISettingsRepository>()));
builder.Services.AddScoped<ISettingsService, SettingsService>();
builder.Services.AddScoped<IPriceApprovalService, PriceApprovalService>();
builder.Services.AddScoped<ISlaughterService, SlaughterService>();
builder.Services.AddScoped<ICostAverageService, CostAverageService>();
builder.Services.AddScoped<IOtpService, OtpService>();
builder.Services.AddScoped<IBankStatementService>(sp => new BankStatementService(
    sp.GetRequiredService<IBankStatementRepository>(),
    sp.GetRequiredService<IInvoiceService>(),
    sp.GetRequiredService<ISupplierService>(),
    sp.GetRequiredService<IClientService>(),
    sp.GetRequiredService<IClientCreditService>(),
    sp.GetRequiredService<IS3Service>(),
    sp.GetRequiredService<IPettyCashRepository>()));

builder.Services.AddScoped<IBankTransactionService>(sp => new BankTransactionService(
    sp.GetRequiredService<IBankTransactionRepository>(),
    sp.GetRequiredService<IBankStatementRepository>(),
    sp.GetRequiredService<IInvoiceService>(),
    sp.GetRequiredService<ISupplierService>(),
    sp.GetRequiredService<IClientService>(),
    sp.GetRequiredService<IClientCreditService>(),
    sp.GetRequiredService<IS3Service>(),
    sp.GetRequiredService<IPettyCashRepository>()));
builder.Services.AddScoped<IDriverStockAllocationService, DriverStockAllocationService>();
builder.Services.AddScoped<IStockLossService, StockLossService>();
builder.Services.AddScoped<IVehicleTrackingService, VehicleTrackingService>();
builder.Services.AddScoped<IBranchRepository>(sp =>
    new BranchRepository(sp.GetRequiredService<IAmazonDynamoDB>(), tableName));
builder.Services.AddScoped<IBranchService, BranchService>();

builder.Services.AddScoped<IPettyCashService>(sp =>
    new PettyCashService(
        sp.GetRequiredService<IPettyCashRepository>(),
        sp.GetRequiredService<IS3Service>(),
        sp.GetRequiredService<IInvoiceRepository>(),
        sp.GetRequiredService<IClientCreditRepository>(),
        sp.GetRequiredService<IClientRepository>()));

// AI Reports
var anthropicApiKey = builder.Configuration["Anthropic:ApiKey"] ?? "";
builder.Services.AddHttpClient("anthropic", client =>
{
    client.DefaultRequestHeaders.Add("x-api-key", anthropicApiKey);
    client.DefaultRequestHeaders.Add("anthropic-version", "2023-06-01");
    client.Timeout = TimeSpan.FromSeconds(300);
});
builder.Services.AddScoped<IAiReportService>(sp => new AiReportService(
    sp.GetRequiredService<IHttpClientFactory>().CreateClient("anthropic"),
    sp.GetRequiredService<IInvoiceRepository>(),
    sp.GetRequiredService<IClientRepository>(),
    sp.GetRequiredService<IClientCreditRepository>(),
    sp.GetRequiredService<ICollectionRequestRepository>(),
    sp.GetRequiredService<IStaffMemberRepository>(),
    sp.GetRequiredService<IPettyCashService>(),
    sp.GetRequiredService<ISpeciesRepository>(),
    sp.GetRequiredService<IDeliveryOrderRepository>(),
    sp.GetRequiredService<IDeliveryRunRepository>(),
    sp.GetRequiredService<IFuelRepository>(),
    sp.GetRequiredService<ISlaughterRepository>(),
    sp.GetRequiredService<IStockLossRepository>(),
    sp.GetRequiredService<IVehicleRepository>(),
    sp.GetRequiredService<IProcurementOrderRepository>(),
    sp.GetRequiredService<IDriverStockAllocationRepository>(),
    sp.GetRequiredService<IDipTankRepository>(),
    sp.GetRequiredService<ISupplierRepository>()));

// PDF + WhatsApp + Invoice notifications
builder.Services.AddScoped<IPdfService, PdfService>();
builder.Services.AddHttpClient<IWhatsAppService, WhatsAppService>();
builder.Services.AddScoped<IInvoiceNotificationService, InvoiceNotificationService>();

// -------------------- Cognito + Branch JWT Auth --------------------
var cognitoRegion = builder.Configuration["Cognito:Region"] ?? "af-south-1";
var userPoolId = builder.Configuration["Cognito:UserPoolId"]
                 ?? throw new InvalidOperationException("Missing Cognito:UserPoolId");

builder.Services.AddScoped<IUserManagementService>(sp =>
    new UserManagementService(
        sp.GetRequiredService<IAmazonCognitoIdentityProvider>(),
        userPoolId));

var authority      = "https://cognito-idp." + cognitoRegion + ".amazonaws.com/" + userPoolId;
// Without a real secret, validate against a throwaway random key so no branch token can be accepted.
var branchJwtSecret = BranchJwtConfig.GetSecret(builder.Configuration)
    ?? Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(48));

builder.Services.AddAuthentication(options =>
{
    options.DefaultScheme          = "MultiScheme";
    options.DefaultChallengeScheme = "MultiScheme";
})
.AddPolicyScheme("MultiScheme", "MultiScheme", options =>
{
    options.ForwardDefaultSelector = ctx =>
    {
        string? auth = ctx.Request.Headers.Authorization;
        if (auth?.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) == true)
        {
            var rawToken = auth["Bearer ".Length..].Trim();
            try
            {
                var handler = new JwtSecurityTokenHandler();
                if (handler.CanReadToken(rawToken))
                {
                    var jwt = handler.ReadJwtToken(rawToken);
                    if (jwt.Claims.Any(c => c.Type == "hub_id"))
                        return "Branch";
                }
            }
            catch { /* fall through to Cognito */ }
        }
        return "Cognito";
    };
})
.AddJwtBearer("Cognito", options =>
{
    options.Authority = authority;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer           = true,
        ValidIssuer              = authority,
        ValidateAudience         = false,
        ValidateLifetime         = true,
        ValidateIssuerSigningKey = true,
        RoleClaimType            = "cognito:groups",
        NameClaimType            = "cognito:username"
    };
})
.AddJwtBearer("Branch", options =>
{
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer           = false,
        ValidateAudience         = false,
        ValidateLifetime         = true,
        ValidateIssuerSigningKey = true,
        IssuerSigningKey         = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(branchJwtSecret)),
        RoleClaimType            = ClaimTypes.Role,
        NameClaimType            = "username"
    };
});

builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("MasterOnly",        p => p.RequireRole("Master", "Owner"));
    options.AddPolicy("OwnerOnly",         p => p.RequireRole("Owner"));
    options.AddPolicy("FinancialAccess",   p => p.RequireRole("Master", "Owner", "Finance", "BranchUser"));
    options.AddPolicy("PettyCashAccess",   p => p.RequireRole("Master", "Owner", "Finance", "Admin", "BranchUser"));
    options.AddPolicy("OperationalAccess", p => p.RequireRole("Master", "Owner", "Finance", "Admin", "HubStaff", "Procurement", "Driver", "BranchUser"));
    options.AddPolicy("UserManagement",    p => p.RequireRole("Master", "Owner", "Admin"));
    options.AddPolicy("DriverOnly",        p => p.RequireRole("Master", "Owner", "Finance", "Admin", "Driver", "BranchUser"));
    options.AddPolicy("AdminOnly",         p => p.RequireRole("Master", "Owner", "Finance", "Admin", "BranchUser"));
    options.AddPolicy("HubStaffOnly",      p => p.RequireRole("Master", "Owner", "Finance", "Admin", "HubStaff", "Procurement", "BranchUser"));
    options.AddPolicy("ProcurementAccess", p => p.RequireRole("Master", "Owner", "Finance", "Admin", "Procurement", "BranchUser"));
    options.AddPolicy("SupplierManagement",   p => p.RequireRole("Master", "Owner", "Admin", "Procurement", "BranchUser"));
    options.AddPolicy("CollectionManagement", p => p.RequireRole("Master", "Owner", "Admin", "HubStaff", "Procurement", "BranchUser"));
});

// -------------------- Cognito Client --------------------
builder.Services.AddSingleton<IAmazonCognitoIdentityProvider>(_ =>
{
    var region = RegionEndpoint.GetBySystemName(cognitoRegion);
    return new AmazonCognitoIdentityProviderClient(region);
});

var app = builder.Build();

app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto
});

if (app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

app.UseSwagger();
app.UseSwaggerUI();

app.UseCors(UiCors);

app.UseExceptionHandler(err => err.Run(async ctx =>
{
    ctx.Response.StatusCode = 500;
    ctx.Response.ContentType = "application/json";
    var ex = ctx.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>();
    var msg = ex?.Error?.Message ?? "An unexpected error occurred.";
    await ctx.Response.WriteAsJsonAsync(new { error = msg });
}));

app.MapMethods("{*path}", new[] { "OPTIONS" }, () => Results.Ok())
   .RequireCors(UiCors);

app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

app.MapGet("/", () => Results.Ok("KwaWicks API is running"));
app.MapGet("/health", () => Results.Ok("ok"));
app.MapGet("/version", () => Results.Ok(new
{
    deployedAt = Environment.GetEnvironmentVariable("BUILD_DATE") ?? "unknown"
})).RequireCors(UiCors);

app.Run();
