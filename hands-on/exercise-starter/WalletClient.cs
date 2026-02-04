using System.Net.Http.Json;
using System.Text.Json;

namespace WalletTransfer;

public class WalletClient
{
    private readonly HttpClient _http;

    public WalletClient(string baseUrl = "http://localhost:5050")
    {
        _http = new HttpClient { BaseAddress = new Uri(baseUrl) };
    }

    public async Task<string> CreateAccountAsync(string name)
    {
        var response = await _http.PostAsJsonAsync("/accounts", new { name, account_id = name });
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        return result.GetProperty("id").GetString()!;
    }

    public async Task<decimal> GetBalanceAsync(string accountId)
    {
        var response = await _http.GetAsync($"/accounts/{accountId}");
        response.EnsureSuccessStatusCode();
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        return result.GetProperty("balance").GetDecimal();
    }

    public async Task CreditAsync(string accountId, decimal amount)
    {
        var response = await _http.PostAsJsonAsync($"/accounts/{accountId}/credit", new { amount });
        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync();
            throw new HttpRequestException($"Credit failed: {error}");
        }
    }

    public async Task DebitAsync(string accountId, decimal amount)
    {
        var response = await _http.PostAsJsonAsync($"/accounts/{accountId}/debit", new { amount });
        if (!response.IsSuccessStatusCode)
        {
            var error = await response.Content.ReadAsStringAsync();
            throw new HttpRequestException($"Debit failed: {error}");
        }
    }

    public async Task ResetAsync()
    {
        await _http.PostAsync("/reset", null);
    }
}
