namespace PostalCode.Models
{
    public class PostalCodeDto
    {
        public string? Governorate { get; set; }
        public string? GovernorateAr { get; set; }
        public string? Id { get; set; }
        public string? Locality { get; set; }
        public string? LocalityAr { get; set; }
        public List<double>? Location { get; set; }   // [lat, lng]
        public string? Postal { get; set; }
    }
}
