namespace PostalCode.Models
{
    public class BuildingCreateRequest
    {
        public string Type { get; set; } = "Feature";
        public GeometryD Geometry { get; set; }
        public PropertiesD Properties { get; set; }
    }

    public class GeometryD
    {
        public string Type { get; set; } = "MultiPolygon";
        public List<List<List<List<double>>>> Coordinates { get; set; }
    }

    public class PropertiesD
    {
        public string? Type { get; set; }
        public string? Postal { get; set; }

    }
}
