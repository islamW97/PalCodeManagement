using System.Collections.Generic;
using System.ComponentModel.DataAnnotations.Schema;
using static System.Net.Mime.MediaTypeNames;
using System.Net.NetworkInformation;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PostalCode.Models
{
    public class Building
    {
        public string Id { get; set; }
        public Feature Feature { get; set; }
        public string Status { get; set; }
        public UserInfo CreatedBy { get; set; }
        public UserInfo UpdatedBy { get; set; }
        [NotMapped] // if using EF Core
        public string CoordinatesJson
        {
            get => Feature?.Geometry?.Coordinates != null
                ? JsonSerializer.Serialize(Feature.Geometry.Coordinates)
                : string.Empty;
            set
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    Feature ??= new Feature();
                    Feature.Geometry ??= new Geometry();
                    Feature.Geometry.Coordinates = JsonSerializer.Deserialize <List< List < List < List<double> >>>> (value);
                }
            }
        }
    }
    public class UserInfo
    {
        public string Id { get; set; }

        public string Username { get; set; }

        public string Email { get; set; }
    }
    public class Feature
    {
        public string Type { get; set; }
        public Geometry Geometry { get; set; }
        public Properties Properties { get; set; }
        public int FeatureId { get; set; }
    }

    public class Geometry
    {
        public string Type { get; set; }

        // This is the real property sent to API
        public List<List<List<List<double>>>> Coordinates { get; set; }

        // This is only for binding from form input (not sent directly)
        [System.ComponentModel.DataAnnotations.Schema.NotMapped]
        public string CoordinatesRaw { get; set; }
    }

    public class Properties
    {
        public string? Type { get; set; }
        public string? Postal { get; set; }
    }
}
