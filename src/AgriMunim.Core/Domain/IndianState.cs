namespace AgriMunim.Core.Domain;

/// <summary>
/// GST state codes used for place-of-supply comparison (intra-state vs inter-state).
/// </summary>
public static class IndianState
{
    private static readonly Dictionary<int, string> Names = new()
    {
        [1] = "Jammu and Kashmir",
        [2] = "Himachal Pradesh",
        [3] = "Punjab",
        [4] = "Chandigarh",
        [5] = "Uttarakhand",
        [6] = "Haryana",
        [7] = "Delhi",
        [8] = "Rajasthan",
        [9] = "Uttar Pradesh",
        [10] = "Bihar",
        [11] = "Sikkim",
        [12] = "Arunachal Pradesh",
        [13] = "Nagaland",
        [14] = "Manipur",
        [15] = "Mizoram",
        [16] = "Tripura",
        [17] = "Meghalaya",
        [18] = "Assam",
        [19] = "West Bengal",
        [20] = "Jharkhand",
        [21] = "Odisha",
        [22] = "Chhattisgarh",
        [23] = "Madhya Pradesh",
        [24] = "Gujarat",
        [25] = "Dadra and Nagar Haveli and Daman and Diu",
        [26] = "Dadra and Nagar Haveli and Daman and Diu",
        [27] = "Maharashtra",
        [28] = "Andhra Pradesh",
        [29] = "Karnataka",
        [30] = "Goa",
        [31] = "Lakshadweep",
        [32] = "Kerala",
        [33] = "Tamil Nadu",
        [34] = "Puducherry",
        [35] = "Andaman and Nicobar Islands",
        [36] = "Telangana",
        [37] = "Andhra Pradesh",
        [38] = "Ladakh",
        [97] = "Other Territory"
    };

    public static bool IsValid(int stateCode) => Names.ContainsKey(stateCode);

    public static string NameOf(int stateCode) => Names.TryGetValue(stateCode, out var name) ? name : string.Empty;

    public static IReadOnlyList<IndianStateOption> All { get; } = Names
        .Select(kv => new IndianStateOption(kv.Key, kv.Value))
        .OrderBy(option => option.Name, StringComparer.Ordinal)
        .ToList();
}

public sealed record IndianStateOption(int Code, string Name);
