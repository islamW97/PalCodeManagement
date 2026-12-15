using System;
using System.Collections.Generic;

namespace PostalCode.Models;

public partial class PostalCode
{
    public int Id { get; set; }

    public double? PostCode { get; set; }

    public string? TownName { get; set; }

    public string? TownCovera { get; set; }

    public string? District { get; set; }
}
