namespace IskoCheck.Web.Services;

public static class CampusBounds
{
    public const decimal South = 14.5959m;
    public const decimal West = 121.0040m;
    public const decimal North = 14.5999m;
    public const decimal East = 121.0130m;
    public const decimal CenterLat = (South + North) / 2;
    public const decimal CenterLng = (West + East) / 2;

    public static bool Contains(decimal lat, decimal lng) =>
        lat >= South && lat <= North && lng >= West && lng <= East;
}
