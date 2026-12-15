using System;
using System.Collections.Generic;

namespace PostalCode.Models;

public partial class BuildingCreatorMapping
{
    public int Id { get; set; }

    public string? BuildingId { get; set; }

    public string? UserId { get; set; }

    public DateTime? CreatedAt { get; set; }
}
