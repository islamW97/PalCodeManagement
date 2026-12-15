namespace PostalCode.Models
{
    public class BuildingUpdateRequest
    {
        public string Id { get; set; }
        public string Status { get; set; }
        public FeatureData Feature { get; set; }
    }

    public class FeatureData
    {
        public string Type { get; set; }
        public GeometryData Geometry { get; set; }
        public PropertiesData Properties { get; set; }
        public int Id { get; set; }
    }

    public class GeometryData
    {
        public string Type { get; set; }

        // MultiPolygon = [[[[]]]] => 4 مستويات
        public List<List<List<List<double>>>> Coordinates { get; set; }
    }

    public class PropertiesData
    {
        public string Type { get; set; }
        public string Postal { get; set; }
    }
}
