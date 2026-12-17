/*
    Inherits from Microsoft.AspNetCore.Identity on how to build an account model
    with the addition of being able to set them as inactive or active rather
    than hard deleting them
*/

using Microsoft.AspNetCore.Identity;

namespace IskoCheck.Web.Models;

public class ApplicationUser : IdentityUser
{
    public bool IsActive { get; set; }
    // Creates an empty collection of window assignments for a newly created user.
    // Mainly for office representatives.
    public ICollection<RepWindowAssignment> RepWindowAssignments { get; set; }
       = new List<RepWindowAssignment>();
}
