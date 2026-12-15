using System;
using System.Collections.Generic;

namespace PostalCode.Models;

public partial class Postal
{
    public int Id { get; set; }

    public string? Geom { get; set; }

    public string? Postal1 { get; set; }

    public string? Latitude { get; set; }

    public string? Longitude { get; set; }

    public string? District { get; set; }

    public string? Town { get; set; }
}
