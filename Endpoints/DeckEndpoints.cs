using Microsoft.AspNetCore.Mvc;
using fyserver.Models;
using fyserver.Services;

namespace fyserver.Endpoints;

public static class DeckEndpoints
{
    public static IEndpointRouteBuilder MapDeckEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapPost("/players/{id}/decks", async (string id, CreateDeck createDeck, HttpContext context, AuthService auth, UserStoreService users) =>
        {
            if (!int.TryParse(id, out var playerId) || playerId <= 0)
                return Results.BadRequest($"Invalid user ID: {id}");
            if (await auth.RequirePlayerAsync(context, playerId) is { } denied) return denied;
            var result = await users.WithUserLockAsync<IResult>(playerId, async user =>
            {
                var deck = new Deck(createDeck, user.Id);
                user.Decks[deck.Id] = deck;

                await users.SaveUserAsync(user);

                return Results.Ok(new DeckSummaryDto(
                    deck.Name,
                    deck.MainFaction,
                    deck.AllyFaction,
                    deck.CardBack,
                    deck.DeckCode,
                    deck.Favorite,
                    deck.Id,
                    deck.PlayerId,
                    deck.LastPlayed.ToString("o"),
                    deck.CreateDate.ToString("o"),
                    deck.ModifyDate.ToString("o")
                ));
            });
            return result ?? Results.NotFound($"User with ID {id} not found");
        });

        app.MapPut("/players/{player_id}/decks/{deck_id}", async (string player_id, int deck_id, [FromBody] DeckAction action, HttpContext context, AuthService auth, UserStoreService users) =>
        {
            if (!int.TryParse(player_id, out var playerId) || playerId <= 0)
                return Results.BadRequest($"Invalid user ID: {player_id}");
            if (await auth.RequirePlayerAsync(context, playerId) is { } denied) return denied;
            var result = await users.WithUserLockAsync<IResult>(playerId, async user =>
            {
                if (user.Decks.TryGetValue(deck_id, out var deck))
                {
                    if (action.Action == "fill")
                    {
                        deck.DeckCode = action.DeckCode;
                        deck.ModifyDate = DateTime.Now;
                    }
                    await users.SaveUserAsync(user);
                }
                return Results.Ok(new EmptyResponseDto());
            });
            return result ?? Results.NotFound($"User with ID {player_id} not found");
        });

        app.MapPut("/players/{player_id}/decks/", async (string player_id, ChangeDeck changeDeck, HttpContext context, AuthService auth, UserStoreService users) =>
        {
            if (!int.TryParse(player_id, out var playerId) || playerId <= 0)
                return Results.BadRequest($"Invalid user ID: {player_id}");
            if (await auth.RequirePlayerAsync(context, playerId) is { } denied) return denied;
            var result = await users.WithUserLockAsync<IResult>(playerId, async user =>
            {
                if (user.Decks.TryGetValue(changeDeck.Id, out var deck))
                {
                    switch (changeDeck.Action)
                    {
                        case "rename":
                            deck.Name = changeDeck.Name;
                            deck.ModifyDate = DateTime.Now;
                            break;
                        case "change_card_back":
                            deck.CardBack = changeDeck.Name;
                            deck.ModifyDate = DateTime.Now;
                            break;
                        case "make_favorite":
                            deck.Favorite = true;
                            deck.ModifyDate = DateTime.Now;
                            break;
                    }

                    await users.SaveUserAsync(user);
                }

                return Results.Ok(new EmptyResponseDto());
            });
            return result ?? Results.NotFound($"User with ID {player_id} not found");
        });

        app.MapDelete("/players/{player_id}/decks/{deck_id}", async (string player_id, int deck_id, HttpContext context, AuthService auth, UserStoreService users) =>
        {
            if (!int.TryParse(player_id, out var playerId) || playerId <= 0)
                return Results.BadRequest($"Invalid user ID: {player_id}");
            if (await auth.RequirePlayerAsync(context, playerId) is { } denied) return denied;
            var result = await users.WithUserLockAsync<IResult>(playerId, async user =>
            {
                user.Decks.Remove(deck_id);
                await users.SaveUserAsync(user);
                return Results.Ok(new EmptyResponseDto());
            });
            return result ?? Results.NotFound($"User with ID {player_id} not found");
        });

        // 这个端点获取卡组详情（预制卡组），暂未使用
        app.MapGet("/items/decks/{id}", (string id) => Results.Ok(""));

        return app;
    }
}

