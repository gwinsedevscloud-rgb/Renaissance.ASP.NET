using System.Security.Cryptography;

namespace Renaissance.Application.Common;

/// <summary>A first password that is easy to read out and hard to guess. Shared by the server and the web app.</summary>
public static class StarterPassword
{
    private static readonly string[] Words =
    [
        "River", "Stone", "Mango", "Cedar", "Lantern", "Harbor", "Meadow", "Falcon", "Copper", "Maple", "Orbit", "Willow",
        "Garden", "Silver", "Candle", "Bridge", "Forest", "Pebble", "Sunset", "Basket", "Cotton", "Island", "Marble", "Pepper",
        "Rocket", "Saddle", "Timber", "Velvet", "Walnut", "Zebra", "Anchor", "Breeze", "Coral", "Desert", "Ember", "Feather",
        "Ginger", "Hammer", "Ivory", "Jungle", "Kettle", "Lemon", "Mirror", "Nectar", "Olive", "Parrot", "Quartz", "Ribbon",
        "Shadow", "Thunder", "Umbrella", "Valley", "Window", "Yellow", "Acorn", "Bamboo", "Canyon", "Dolphin", "Eagle", "Flute",
        "Guitar", "Honey", "Indigo", "Jasmine"
    ];

    public static string New()
    {
        static int Pick(int max) => RandomNumberGenerator.GetInt32(max);
        return $"{Words[Pick(Words.Length)]}-{Words[Pick(Words.Length)].ToLowerInvariant()}-{Words[Pick(Words.Length)].ToLowerInvariant()}-{10 + Pick(90)}";
    }
}
