using System.Text.Json;
using Discord;
using Discord.WebSocket;
using Lavalink4NET.Extensions;
using SMASSB.Commands;
using SMASSB.Models;
using SMASSB.ServiceHandlers;

namespace SMASSB;

public class Program {
    
    private DiscordSocketClient? _client;
    private ulong _guildId;
    
    private CommandHandler? _commandHandler;
    private ExtraneousHandler? _extraneousHandler;
    private LogHandler? _logHandler;
    private MeetingSystem? _meetingSystem;
    private ReminderService? _reminderService;
    private InactivityService? _inactivityService;
    private NewsService? _newsService;
    private DatabaseService? _db;
    
    private static IServiceProvider? _serviceProvider;
    private static readonly HashSet<ulong>? StartedLoops = [];
    private static readonly Lock StartedLoopsLock = new();

    /// <summary>
    /// I didn't like the old summary, so I'm changing it.
    /// This is where the program begins; it finds Main() and runs whatever is inside.
    /// </summary>
    public static async Task Main() => await new Program().RunAsync();

    /// <summary>
    /// This is where the bot logs into the Discord client.
    /// It's also where most of our services are received for the first time.
    /// It's also where threads begin running.
    /// It's also where we log things, react to things, and run our time-based methods.
    /// Y'know, just in case you couldn't read.
    /// </summary>
    private async Task RunAsync() {
        
        _serviceProvider = CreateProvider();
        _client = _serviceProvider.GetRequiredService<DiscordSocketClient>();
        _commandHandler = _serviceProvider.GetRequiredService<CommandHandler>();
        _extraneousHandler = _serviceProvider.GetRequiredService<ExtraneousHandler>();
        _logHandler = _serviceProvider.GetRequiredService<LogHandler>();
        _meetingSystem = _serviceProvider.GetRequiredService<MeetingSystem>();
        _reminderService = _serviceProvider.GetRequiredService<ReminderService>();
        _inactivityService = _serviceProvider.GetRequiredService<InactivityService>();
        _newsService = _serviceProvider.GetRequiredService<NewsService>();
        _db = _serviceProvider.GetRequiredService<DatabaseService>();

        StartPendingGameServer();

        var token = Environment.GetEnvironmentVariable("BOT_TOKEN") ?? throw new Exception("BOT_TOKEN environment variable not set.");
        _guildId = ulong.Parse(Environment.GetEnvironmentVariable("GUILD_ID") ?? throw new Exception("GUILD_ID environment variable not set."));
        
        _client.Log += Log;
        _client.ButtonExecuted += _extraneousHandler.ButtonHandler;
        _client.MessageReceived += _meetingSystem.HandleMeetingMessage;
        
        _client.ReactionAdded += (cache, channel, reaction) => { _ = Task.Run(async () => await _extraneousHandler.ReactionAddedHandler(_client.GetGuild(_guildId), cache, channel, reaction)); return Task.CompletedTask; };
        _client.ReactionRemoved += (cache, channel, reaction) => { _ = Task.Run(async () => await _extraneousHandler.ReactionRemovedHandler(_client.GetGuild(_guildId), cache, channel, reaction)); return Task.CompletedTask; };
        _client.UserVoiceStateUpdated += (user, before, after) => { _ = Task.Run(async () => await _extraneousHandler.VoiceStateUpdatedAsync(user, before, after, _client.GetGuild(_guildId))); return Task.CompletedTask; };

        _client.GuildMemberUpdated += (before, after) => { _ = Task.Run(async () => await _logHandler.LogMemberUpdate(before, after, _client.GetGuild(_guildId))); return Task.CompletedTask; };
        _client.InviteCreated += (invite) => { _ = Task.Run(async () => { await _logHandler.LogInvite(invite, _client.GetGuild(_guildId)); }); return Task.CompletedTask; };
        _client.UserJoined += (user) => { _ = Task.Run(async () => await _logHandler.LogUserJoined(user, _client.GetGuild(_guildId))); return Task.CompletedTask; };
        _client.UserLeft += (userGuild, user) => { _ = Task.Run(async () => await _logHandler.LogMemberLeft(userGuild, user)); return Task.CompletedTask; };
        _client.UserBanned += (user, userGuild) => { _ = Task.Run(async () => await _logHandler.LogMemberBanned(user, userGuild)); return Task.CompletedTask; };
        _client.MessageDeleted += (message, messageChannel) => { _ = Task.Run(async () => await _logHandler.LogMessageDelete(message, messageChannel, _client.GetGuild(_guildId))); return Task.CompletedTask; };
        _client.MessageUpdated += (beforemessage, aftermessage, messageChannel) => { _ = Task.Run(async () => await _logHandler.LogMessageUpdate(beforemessage, aftermessage, messageChannel, _client.GetGuild(_guildId))); return Task.CompletedTask; };
        _client.WebhooksUpdated += (userGuild, channel) => { _ = Task.Run(async () => await _logHandler.LogWebhookUpdate(userGuild, channel)); return Task.CompletedTask; };
        _client.ModalSubmitted += (modal) => { _ = Task.Run(async () => await _extraneousHandler.ModalHandler(modal)); return Task.CompletedTask; };
        
        _client.AutocompleteExecuted += async (interaction) => {
            if (interaction.Data.Current.Name == "id_type") { await _extraneousHandler.IdAutocompleteHandler(interaction); }
            if (interaction.Data.Current.Name == "add_apps") { await _extraneousHandler.CollectedAppAutocompleteHandler(interaction); }
            if (interaction.Data.Current.Name == "remove_apps") { await _extraneousHandler.AppAutocompleteHandler(interaction); }
            if (interaction.Data.Current.Name == "case_type") { await _extraneousHandler.CaseAutocompleteHandler(interaction); }
            if (interaction.Data.Current.Name == "charm_type") { await _extraneousHandler.CharmAutocompleteHandler(interaction); }
            if (interaction.Data.Current.Name == "wallpaper_type") { await _extraneousHandler.WallpaperAutocompleteHandler(interaction); }
            if (interaction.Data.Current.Name == "task_name") { await _extraneousHandler.TaskAutocompleteHandler(interaction); }
            if (interaction.Data.CommandName == "unitassignment") await _extraneousHandler.LocationAutocompleteHandler(interaction);
        };
        
        _client.Ready += async () => {
    
        var guild = _client.GetGuild(_guildId); 
        
        _ = Task.Run(async () => {
            await _logHandler.CreateOrUpdateStatChannel();
            await _commandHandler.RegisterCommands();
            _reminderService.Start();
            _inactivityService.RegisterEvents();

            if (StartedLoops != null) {
                bool shouldStartLoops;
                
                lock (StartedLoopsLock) {
                    shouldStartLoops = StartedLoops.Add(guild.Id);
                }
                
                if (shouldStartLoops) {
                    // _ = _extraneousHandler.KickUnEnlisted(guild);
                    _ = _extraneousHandler.AutoEnlistKohosei(guild);
                    _ = _extraneousHandler.WeeklyEarningsRollover();
                    _ = _extraneousHandler.BiweeklyQuotaRollover();
                    _ = _newsService.AnnounceNews();
                    _ = SyncAllRanksToMagazine(guild);
                }
            }
        });
    };
        
        await _client.LoginAsync(TokenType.Bot, token);
        await _client.StartAsync();
        
        await Task.Delay(-1);
    }
    
    /// <summary>
    /// Runs a good for nothing miniscule HTTP server so that the stupid games can be run side by side.
    /// </summary>
    private void StartPendingGameServer() {

        var builder = WebApplication.CreateBuilder();
        var app = builder.Build();

        app.MapGet("/pending-game/{userId}", (string userId) => {
            var game = _db?.GetPendingGame(userId);
            return Results.Ok(new { game });
        });

        app.MapPost("/pending-game", async (HttpContext context) => {
            var body = await JsonSerializer.DeserializeAsync<PendingGameRequest>(context.Request.Body);
            if (body is null || string.IsNullOrEmpty(body.UserId) || string.IsNullOrEmpty(body.Game))
                return Results.BadRequest();

            _db?.SetPendingGame(body.UserId, body.Game);
            return Results.Ok();
        });
        
        _ = app.RunAsync($"http://0.0.0.0:{Environment.GetEnvironmentVariable("PORT") ?? "8080"}");
    }

    private record PendingGameRequest(string UserId, string Game);
    
    /// <summary>
    /// Sends rank data to the Magazine website. Doesn't work right now for some reason, and it's pissing me off.
    /// </summary>
    private async Task SyncAllRanksToMagazine(SocketGuild guild) {
        
        try {
            if (_db != null) {
                var allRanks = await _db.GetAllRanks();

                var ok = _extraneousHandler != null && await _db.PushRanksAsync(allRanks, guild.Id, replaceAll: true);
                if (!ok) 
                    if (_logHandler != null) await _logHandler.LogExceptionWatch(guild.Id, text: "Server returned everything but OK during PushRank(s)Async to Magazine.");
            }
        } catch (Exception ex) {
            if (_logHandler != null) await _logHandler.LogExceptionWatch(guild.Id, text: $"Error in the Program.cs SYNCALLRANKSTOMAGAZINE method.\n{ex.Message}");
        }
    }

    /// <summary>
    /// Gets sent to our backend and ExceptionWatch.
    /// </summary>
    private async Task<Task> Log(LogMessage msg) {
        
        Console.WriteLine(msg.ToString());
        _guildId = ulong.Parse(Environment.GetEnvironmentVariable("GUILD_ID") ?? throw new Exception("GUILD_ID environment variable not set."));
        
        return Task.CompletedTask;
    }
    
    /// <summary>
    /// Providers help us get the things our classes need. Whenever you add a new System, please put them here.
    /// </summary>
    private static ServiceProvider CreateProvider() {
        
        var guildId = ulong.Parse(Environment.GetEnvironmentVariable("GUILD_ID") ?? throw new Exception("GUILD_ID environment variable not set."));
        var config = new DiscordSocketConfig {
            
            MessageCacheSize = 100,
            GatewayIntents = GatewayIntents.Guilds
                             | GatewayIntents.GuildMembers
                             | GatewayIntents.GuildMessages
                             | GatewayIntents.GuildMessageReactions
                             | GatewayIntents.GuildVoiceStates
                             | GatewayIntents.GuildInvites
                             | GatewayIntents.MessageContent
                             | GatewayIntents.AllUnprivileged,
                             AlwaysDownloadUsers = true
        };
        
        return new ServiceCollection()
            .AddSingleton(config)
            .AddSingleton(new GuildConfiguration(guildId))
            
            .AddSingleton<DiscordSocketClient>()
            .AddSingleton<CommandHandler>()
            .AddSingleton<ExtraneousHandler>()
            .AddSingleton<LogHandler>()
            .AddSingleton<DatabaseService>()
            
            .AddSingleton<RewardSystem>()
            .AddSingleton<RoleSystem>()
            .AddSingleton<MeetingSystem>()
            .AddSingleton<IdSystem>()
            .AddSingleton<PointSystem>()
            .AddSingleton<GeneralSystem>()
            .AddSingleton<CellSystem>()
            .AddSingleton<ShopSystem>()
            .AddSingleton<TaskSystem>()
            .AddSingleton<MusicSystem>()
            
            .AddSingleton<ReminderService>()
            .AddSingleton<NewsService>()
            .AddSingleton<InactivityService>()
            
            .AddHostedService(sp => sp.GetRequiredService<InactivityService>()).AddLavalink().ConfigureLavalink(audioConfig => {

                var host = Environment.GetEnvironmentVariable("LAVALINK_HOST") ?? "localhost";
                var port = Environment.GetEnvironmentVariable("SERVER_PORT") ?? "2333";
                var password = Environment.GetEnvironmentVariable("LAVALINK_PASSWORD") ?? "youshallnotpass";

                audioConfig.BaseAddress = new Uri($"http://{host}:{port}");
                audioConfig.Passphrase = password;
                audioConfig.ReadyTimeout = TimeSpan.FromSeconds(15);
                audioConfig.Label = "SangoFM";
            })
            
        .BuildServiceProvider();
    }
}