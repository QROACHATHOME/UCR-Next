using System.Text.Json.Serialization;

namespace UcrNext.Core;

/// <summary>Which profiles the profile list shows.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProfileShow
{
    All,
    /// <summary>Profiles switched on, whether or not they are working at this moment.</summary>
    On,
    /// <summary>Profiles working right now: mapping is on, and their program and controllers are there.</summary>
    Active,
}

/// <summary>Order of the profile list.</summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ProfileSort { NameAscending, NameDescending, NewestFirst, OldestFirst }

/// <summary>Filtering and ordering of the profile list (the window and the automation API share it).</summary>
public static class ProfileListFilter
{
    /// <param name="find">Part of the profile's name; empty = any.</param>
    public static bool Matches(ProfileShow show, string? find, string name, bool enabled, bool active) =>
        (show == ProfileShow.All || (show == ProfileShow.On ? enabled : active)) &&
        (string.IsNullOrWhiteSpace(find) || name.Contains(find.Trim(), StringComparison.CurrentCultureIgnoreCase));

    /// <summary>Profiles with the same creation time are ordered by name.</summary>
    public static int Compare(ProfileSort sort, Profile a, Profile b)
    {
        int byName = StringComparer.CurrentCultureIgnoreCase.Compare(a.Name, b.Name);
        int byDate = Nullable.Compare(a.Created, b.Created);
        return sort switch
        {
            ProfileSort.NameDescending => -byName,
            ProfileSort.NewestFirst => byDate != 0 ? -byDate : byName,
            ProfileSort.OldestFirst => byDate != 0 ? byDate : byName,
            _ => byName,
        };
    }
}
