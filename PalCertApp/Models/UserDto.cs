namespace PostalCode.Models
{
    public class UserDto
    {
        public string? Id { get; set; }
        public string Name { get; set; } = "";
        public string Email { get; set; } = "";
        public string Phone { get; set; } = "";
        public string? Password { get; set; }

        public long CreatedOn { get; set; }     // ✅ NEW
        public bool SuperAdmin { get; set; }    // ✅ NEW
        public List<string> Roles { get; set; } = new(); // ✅ Optional

        public int RemainingTrials { get; set; }
        public bool Locked { get; set; }
        public bool Enabled { get; set; }
        public bool Activated { get; set; }
        public string? Username { get; set; }
        public bool PhoneVerified { get; set; }
        public bool AccountNonExpired { get; set; }
        public bool CredentialsNonExpired { get; set; }
        public List<Authority> Authorities { get; set; } = new();
        public bool AccountNonLocked { get; set; }
    }
}
