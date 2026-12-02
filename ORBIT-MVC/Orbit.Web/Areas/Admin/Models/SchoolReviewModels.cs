using System.ComponentModel.DataAnnotations;
using Orbit.Web.Data;
using Orbit.Web.Controllers;

namespace 
Orbit.Web.Areas.Admin.Models.SchoolReview
;

    public sealed record PendingSchool(Guid Id, string Name, string Location, string Type, string Contact, string RequestedBy, DateTime CreatedAt);
