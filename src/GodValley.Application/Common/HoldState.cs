namespace GodValley.Application.Common;

/// <summary>Whether a room or table can still be booked for some dates or a time. Later values win when several apply.</summary>
public enum HoldState
{
    Free = 0,
    /// <summary>Someone booked it, but staff have not confirmed the booking yet.</summary>
    OnHold = 1,
    /// <summary>Staff confirmed the booking, or the guest is already here.</summary>
    Reserved = 2,
}
