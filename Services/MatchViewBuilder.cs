using fyserver.Models;

namespace fyserver.Services;

/// <summary>组装回放与观战共用的对局视图（与重连返回体一致）。</summary>
public static class MatchViewBuilder
{
    public static MatchReconnect Build(MatchStartingInfo info, IEnumerable<MatchAction> actions, CodecService codec,
        int viewPlayerId, MulliganResult? mulliganLeft, MulliganResult? mulliganRight)
    {
        var starting = info.MatchAndStartingData;
        var isLeft = starting.StartingData.PlayerIdLeft == viewPlayerId;
        return new MatchReconnect
        {
            Actions = actions.OrderBy(x => x.ActionId).Select(x => codec.Encode(x)).ToArray(),
            LocalSubactions = info.LocalSubactions,
            Match = starting.Match with
            {
                ActionPlayerId = viewPlayerId,
                ActionSide = isLeft ? "left" : "right",
                Actions = []
            },
            MulliganLeft = mulliganLeft,
            MulliganRight = mulliganRight,
            SameTurn = false,
            StartingData = starting.StartingData,
            TimeSinceStartOfTurn = -1,
            WaitingForSitNGoMatch = false
        };
    }

    /// <summary>已结束对局的视图。record.StartingInfo 必须非空。</summary>
    public static MatchReconnect BuildFinished(MatchHistoryDocument record, IEnumerable<MatchAction> actions,
        CodecService codec, int viewPlayerId)
    {
        var state = Build(record.StartingInfo!, actions, codec, viewPlayerId, record.MulliganLeft, record.MulliganRight);
        var winnerSide = record.Summary.WinnerSide;
        state.Match = state.Match with
        {
            Status = GameConstants.Finished,
            WinnerId = winnerSide == "left" ? record.Summary.LeftPlayerId :
                winnerSide == "right" ? record.Summary.RightPlayerId : 0,
            WinnerSide = winnerSide ?? "",
            // 带调度结果时状态需与之一致，否则客户端会停在调度阶段。
            PlayerStatusLeft = record.MulliganLeft != null ? GameConstants.MulliganDone : state.Match.PlayerStatusLeft,
            PlayerStatusRight = record.MulliganRight != null ? GameConstants.MulliganDone : state.Match.PlayerStatusRight
        };
        return state;
    }

    /// <summary>读取历史对局中 ActionId 大于 afterActionId 的全部动作；记录不存在返回 null。</summary>
    public static async Task<List<MatchAction>?> LoadActionsAsync(MatchHistoryService history, int matchId,
        int afterActionId, CancellationToken cancellationToken)
    {
        var actions = new List<MatchAction>();
        var cursor = afterActionId;
        while (true)
        {
            var page = await history.GetActionsAsync(matchId, cursor, 1000, cancellationToken);
            if (page == null) return null;
            actions.AddRange(page.Actions);
            if (!page.HasMore) return actions;
            if (page.NextActionId <= cursor) throw new InvalidOperationException("Stored replay actions have an invalid cursor");
            cursor = page.NextActionId;
        }
    }
}
