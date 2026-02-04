using System.Net.Http.Json;
using System.Text.Json;

namespace WalletTransfer;

/// <summary>
/// HTTP client for the Flaky Wallet Service.
/// All methods can throw exceptions due to network issues or service failures.
/// </summary>
public class WalletClient
{
    private readonly HttpClient _http;
    private readonly string _baseUrl;

    public WalletClient(string baseUrl = "http://localhost:5050")
    {
        _baseUrl = baseUrl;
        _http = new HttpClient { BaseAddress = new Uri(baseUrl) };
    }

    /// <summary>
    /// Create a new account. Returns the account ID.
    /// </summary>
    public async Task<string> CreateAccountAsync(string name)
    {
        var response = await _http.PostAsJsonAsync("/accounts", new { name });
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        return result.GetProperty("id").GetString()!;
    }

    /// <summary>
    /// Get account balance. Returns current balance.
    /// </summary>
    public async Task<decimal> GetBalanceAsync(string accountId)
    {
        var response = await _http.GetAsync($"/accounts/{accountId}");
        response.EnsureSuccessStatusCode();

        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        return result.GetProperty("balance").GetDecimal();
    }

    /// <summary>
    /// Credit (add money to) an account.
    /// ⚠️ THIS CAN FAIL RANDOMLY - the service has a configurable failure rate!
    /// </summary>
    public async Task CreditAsync(string accountId, decimal amount)
    {
        var response = await _http.PostAsJsonAsync($"/accounts/{accountId}/credit", new { amount });

        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync();
            throw new HttpRequestException($"Credit failed ({response.StatusCode}): {error}");
        }
    }

    /// <summary>
    /// Debit (remove money from) an account.
    /// ⚠️ THIS CAN FAIL RANDOMLY - the service has a configurable failure rate!
    /// </summary>
    public async Task DebitAsync(string accountId, decimal amount)
    {
        var response = await _http.PostAsJsonAsync($"/accounts/{accountId}/debit", new { amount });

        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync();
            throw new HttpRequestException($"Debit failed ({response.StatusCode}): {error}");
        }
    }

    /// <summary>
    /// Reset all data in the service.
    /// </summary>
    public async Task ResetAsync()
    {
        await _http.PostAsync("/reset", null);
    }
}
