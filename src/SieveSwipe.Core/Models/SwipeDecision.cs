namespace SieveSwipe.Core.Models;

public enum SwipeDecision
{
    Keep,
    Delete,
    Skip
}

public sealed record DeckActionRecord(FileItem Item, SwipeDecision Decision, int CardIndex);
