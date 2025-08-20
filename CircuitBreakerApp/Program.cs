using CircuitBreakerApp;
using Polly;
using Polly.CircuitBreaker;

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.

var usersRetry = Policy.Handle<Exception>(PolicyHelpers.IsTransient)
    .WaitAndRetryAsync(
        retryCount: 3,
        sleepDurationProvider: attempt => TimeSpan.FromSeconds(Math.Pow(2, attempt)),
        onRetry: (ex, timeSpan, retryCount, ctx) =>
            Console.WriteLine($"{ex} [UsersPolicy] Retry {retryCount} after {timeSpan}.")
    );

var usersCircuit = Policy.Handle<Exception>(PolicyHelpers.IsTransient)
    .CircuitBreakerAsync(
        exceptionsAllowedBeforeBreaking: 2,
        durationOfBreak: TimeSpan.FromSeconds(30),
        onBreak: (ex, circuitState, timeSpan, ctx) =>
            Console.WriteLine($"{ex} [UsersPolicy] Circuit opened for {timeSpan}. Current state is: {circuitState}."),
        onReset: (ctx) =>
            Console.WriteLine("[UsersPolicy] Circuit reset."),
        onHalfOpen: () => Console.WriteLine("[UsersPolicy] Circuit half-open.")
    );

var usersPolicy = Policy.WrapAsync(usersRetry, usersCircuit);

// Roles policy: Retry 5x linear backoff + circuit breaker (3 faults -> 60s)
var rolesRetry = Policy.Handle<Exception>(PolicyHelpers.IsTransient)
    .WaitAndRetryAsync(
        retryCount: 5,
        sleepDurationProvider: attempt => TimeSpan.FromSeconds(1 + attempt), // 2s,3s,4s...
        onRetry: (ex, timeSpan, retryCount, ctx) =>
            Console.WriteLine($"{ex} [RolesPolicy] Retry {retryCount} after {timeSpan}.")
    );

var rolesCircuit = Policy.Handle<Exception>(PolicyHelpers.IsTransient)
    .CircuitBreakerAsync(
        exceptionsAllowedBeforeBreaking: 3,
        durationOfBreak: TimeSpan.FromMinutes(1),
        onBreak: (ex, circuitState, timeSpan, ctx) =>
            Console.WriteLine($"{ex} [RolesPolicy] Circuit opened for {timeSpan}. Current state is: {circuitState}."),
        onReset: (ctx) =>
            Console.WriteLine("[RolesPolicy] Circuit reset."),
        onHalfOpen: () => Console.WriteLine("[RolesPolicy] Circuit half-open.")
    );

var rolesPolicy = Policy.WrapAsync(rolesRetry, rolesCircuit);

// --- Register policy holders in DI so endpoints use DI instead of captured variables ---

var usersPolicyHolder = new UsersPolicyHolder(usersPolicy);

builder.Services.AddSingleton(usersPolicyHolder);

builder.Services.AddSingleton(new RolesPolicyHolder(rolesPolicy));

var app = builder.Build();

// Configure the HTTP request pipeline.

// Endpoint: "users" -> write "hello1" to myfile1.txt
app.MapGet("/users", async (
    UsersPolicyHolder usersPolicyHolder,
    ILoggerFactory loggerFactory) =>
{
    var logger = loggerFactory.CreateLogger("UsersEndpoint");

    var path = Path.Join(Directory.GetCurrentDirectory(), "myfile1.txt");

    try
    {
        await usersPolicyHolder.Policy.ExecuteAsync(async () =>
        {
            // Ensure parent directory exists (optional, safe to call before writing)
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            // Write file content
            await File.WriteAllTextAsync(path, "User add +1");
        });

        return Results.Ok(new { path, message = "User is added and file is written" });
    }
    catch (BrokenCircuitException bce)
    {
        logger.LogWarning(bce, "[UsersEndpoint] Circuit is open. Returning 503.");
        return Results.StatusCode(503);
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "[UsersEndpoint] Unexpected error writing file.");
        return Results.Problem(detail: ex.Message, statusCode: 500);
    }
});

// Endpoint: "roles" -> write "hello2" to myfile2.txt
app.MapGet("/roles", async (
    RolesPolicyHolder rolesPolicyHolder,
    ILoggerFactory loggerFactory) =>
{
    var logger = loggerFactory.CreateLogger("RolesEndpoint");

    var path = Path.Join(Directory.GetCurrentDirectory(), "myfile2.txt");

    try
    {
        await rolesPolicyHolder.Policy.ExecuteAsync(async () =>
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }

            await File.WriteAllTextAsync(path, "Role add +1");
        });

        return Results.Ok(new { path, message = "Role is added and file is written" });
    }
    catch (BrokenCircuitException bce)
    {
        logger.LogWarning(bce, "[RolesEndpoint] Circuit is open. Returning 503.");
        return Results.StatusCode(503);
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "[RolesEndpoint] Unexpected error writing file.");
        return Results.Problem(detail: ex.Message, statusCode: 500);
    }
});

app.Run();