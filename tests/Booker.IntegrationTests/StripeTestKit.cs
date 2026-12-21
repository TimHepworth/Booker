using System.Net;
using System.Text;
using Booker.Application.Payments;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace Booker.IntegrationTests;

/// <summary>Sends signed webhooks to the real endpoints, runs the webhook worker's step and reads state for assertions.</summary>
internal sealed class StripeTestKit(SqlServerFixture sql)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public FakeStripe Stripe => sql.Web.Services.GetRequiredService<FakeStripe>();

    public IServiceProvider Services => sql.Web.Services;

    /// <summary>Posts an event as Stripe would, signed with the endpoint's secret unless another is given.</summary>
    public Task<HttpStatusCode> SendAsync(StripeEndpoint endpoint, string payload, string? secret = null, DateTimeOffset? signedAt = null)
    {
        secret ??= endpoint == StripeEndpoint.Platform ? FakeStripe.PlatformSecret : FakeStripe.ConnectSecret;
        return SendRawAsync(endpoint, payload, FakeStripe.Sign(payload, secret, signedAt));
    }

    /// <summary>Posts a body with any Stripe-Signature header (or none).</summary>
    public async Task<HttpStatusCode> SendRawAsync(StripeEndpoint endpoint, string body, string? signature)
    {
        using var http = sql.Web.CreateClient();
        using var content = new StringContent(body, Encoding.UTF8, "application/json");
        if (signature is not null)
        {
            content.Headers.Add("Stripe-Signature", signature);
        }

        var path = endpoint == StripeEndpoint.Platform ? "/webhooks/stripe/platform" : "/webhooks/stripe/connect";
        using var response = await http.PostAsync(new Uri(path, UriKind.Relative), content, Ct);
        return response.StatusCode;
    }

    /// <summary>Sends the event and waits until the worker step has settled it (other tests' events may be in the same batch).</summary>
    public async Task<string> DeliverAsync(StripeEndpoint endpoint, string payload)
    {
        Assert.Equal(HttpStatusCode.OK, await SendAsync(endpoint, payload));
        var id = System.Text.Json.JsonDocument.Parse(payload).RootElement.GetProperty("id").GetString()!;
        await SettleAsync(id);
        return id;
    }

    public async Task SettleAsync(string stripeEventId)
    {
        for (var i = 0; i < 100; i++)
        {
            await ProcessAsync();
            var status = await EventStatusAsync(stripeEventId);
            if (status is not ("Pending" or "Processing"))
            {
                return;
            }

            await Task.Delay(50, Ct);
        }

        Assert.Fail("Stripe event " + stripeEventId + " was not processed.");
    }

    public async Task ProcessAsync()
    {
        using var scope = Services.CreateScope();
        var processor = scope.ServiceProvider.GetRequiredService<StripeWebhookProcessor>();
        while (await processor.ProcessPendingAsync(cancellationToken: Ct) > 0)
        {
        }
    }

    public async Task CloseStaleAsync()
    {
        using var scope = Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<CustomerPaymentService>().CloseStaleCheckoutsAsync(Ct);
    }

    public Task<string?> EventStatusAsync(string stripeEventId) =>
        ScalarAsync<string>("SELECT ProcessingStatus FROM dbo.KB_StripeWebhookEvents WHERE StripeEventId = @p0", stripeEventId);

    /// <summary>Test-only reads through the admin connection; the application itself only uses stored procedures.</summary>
    public async Task<T?> ScalarAsync<T>(string text, params object[] parameters)
    {
        await using var connection = await sql.OpenAdminAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = text;
        for (var i = 0; i < parameters.Length; i++)
        {
            command.Parameters.Add(new SqlParameter("@p" + i, parameters[i]));
        }

        var value = await command.ExecuteScalarAsync(Ct);
        return value is null or DBNull ? default : (T)value;
    }

    public async Task ExecuteAsync(string text, params object[] parameters)
    {
        await using var connection = await sql.OpenAdminAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = text;
        for (var i = 0; i < parameters.Length; i++)
        {
            command.Parameters.Add(new SqlParameter("@p" + i, parameters[i]));
        }

        await command.ExecuteNonQueryAsync(Ct);
    }
}
