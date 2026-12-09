namespace SimsModManager.Core.Classification;

/// <summary>
/// Maps the game's CAS BodyType value (an int stored in every CAS part) to our subcategory.
/// Values follow the game's BodyType tuning enum (HAT = 1, HAIR = 2, … SKIN_OVERLAY = 58).
/// VERIFY against real CC files in tests/fixtures/private before relying on the less common ranges.
/// </summary>
public static class BodyTypes
{
    public static CasSubcategory ToSubcategory(int bodyType) => bodyType switch
    {
        1 => CasSubcategory.Hat,
        2 => CasSubcategory.Hair,
        5 => CasSubcategory.FullBody,
        6 => CasSubcategory.Top,
        7 => CasSubcategory.Bottom,
        8 => CasSubcategory.Shoes,
        >= 9 and <= 27 => CasSubcategory.Accessory,         // cummerbund, earrings, glasses, necklace, gloves, bracelets, piercings, rings
        28 => CasSubcategory.FacialHair,
        29 or (>= 30 and <= 33) or 37 => CasSubcategory.Makeup, // lipstick, eyeshadow, eyeliner, blush, facepaint, mascara
        34 => CasSubcategory.Eyebrows,
        35 => CasSubcategory.Eyes,
        36 or 42 => CasSubcategory.Accessory,               // socks, tights
        >= 38 and <= 41 => CasSubcategory.SkinDetail,       // forehead crease, freckles, dimples
        43 or 44 or (>= 55 and <= 58) => CasSubcategory.SkinDetail, // moles, mouth crease, skin overlay
        >= 45 and <= 54 => CasSubcategory.Tattoo,
        _ => CasSubcategory.Other,
    };

    /// <summary>Plausibility check used by the CASP reader to reject misparsed data.</summary>
    public static bool IsPlausible(int bodyType) => bodyType is >= 0 and <= 512;
}
