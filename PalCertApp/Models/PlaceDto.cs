namespace PostalCode.Models
{
    public class PlaceDto
    {
        public string? Id { get; set; }              // _id
        public string? Name { get; set; }
        public string? NameAr { get; set; }
        public string? NameEn { get; set; }
        public string? Type { get; set; }

        public string? Governorate { get; set; }
        public string? GovernorateAr { get; set; }
        public string? Locality { get; set; }
        public string? LocalityAr { get; set; }

        public double Latitude { get; set; }
        public double Longitude { get; set; }
        public int Weight { get; set; }

        // nested location object
        public LocationDto? Location { get; set; }
    }

    public class LocationDto
    {
        public double Lat { get; set; }
        public double Lng { get; set; }
    }
}
