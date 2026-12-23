namespace SMASSB.ServiceHandlers;

using System.Text.Json;
using Discord;
using Discord.WebSocket;
using Models;

public class NewsService {

    private readonly DiscordSocketClient _client;
    private readonly LogHandler _logHandler;
    private readonly ulong? _guildId;
    private static readonly HttpClient Http = new();

    internal record NewsItem(string Id, string Date, string Title, string Summary, string Image, string Url);

    public NewsService(DiscordSocketClient client, 
                        LogHandler logHandler, 
                        GuildConfiguration guildConfig) {

        _client = client;
        _logHandler = logHandler;
        _guildId = guildConfig.GuildId;
    }

    public async Task AnnounceNews() {

        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(2));
        await RunNewsIfDue();
        
        while (await timer.WaitForNextTickAsync()) {
            await RunNewsIfDue();
        }
    }

    private async Task RunNewsIfDue() {

        var guild = _client.GetGuild((ulong)_guildId!);

        try {
            var json = await Http.GetStringAsync($"https://www.sango.asia/news.json?t={DateTimeOffset.UtcNow.ToUnixTimeSeconds()}");
            var items = JsonSerializer.Deserialize<List<NewsItem>>(json, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];

            if (!File.Exists("news-announced.txt")) {
                await File.WriteAllLinesAsync("news-announced.txt", items.Select(item => item.Id));
                return;
            }

            var announced = (await File.ReadAllLinesAsync("news-announced.txt")).ToHashSet();
            var channel = guild.GetChannel(1542227176387121182) as ITextChannel;
            if (channel == null) return;

            foreach (var item in items.Where(item => !announced.Contains(item.Id))) {

                var builder = new EmbedBuilder()
                    .WithDescription($"### [{item.Title.Replace("[", "\\[").Replace("]", "\\]")}](https://www.sango.asia{item.Url})\n{item.Summary}\n\n> Come check out this article over at SANGO.asia!")
                    .WithColor(0x44786F);

                if (!string.IsNullOrWhiteSpace(item.Image)) {
                    builder.WithImageUrl(item.Image.StartsWith("http") ? item.Image : "https://www.sango.asia" + item.Image);
                }

                await channel.SendMessageAsync($"<@&{1577531543700766771}>", embed: builder.Build());
                await File.AppendAllLinesAsync("news-announced.txt", [item.Id]);
                await Task.Delay(1500);
            }

        } catch (Exception ex) {
            await _logHandler.LogExceptionWatch(guild.Id, exception: ex, text: "News error.");
        }
    }
}