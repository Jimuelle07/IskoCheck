namespace IskoCheck.Web.Services;

public static class CampusBounds
{
    // Extent of the OpenStreetMap building centroids in data/pup-main-offices.json
    // plus ~45 m padding. Widen this box if a sourced office lies outside it.
    public const decimal South = 14.5962m;
    public const decimal West = 121.0037m;
    public const decimal North = 14.6000m;
    public const decimal East = 121.0115m;
    public const decimal CenterLat = (South + North) / 2;
    public const decimal CenterLng = (West + East) / 2;

    public static bool Contains(decimal lat, decimal lng) =>
        lat >= South && lat <= North && lng >= West && lng <= East;
}
