using System.ComponentModel.DataAnnotations;
using Orbit.Web.Data;
using Orbit.Web.Controllers;

namespace 
Orbit.Web.Areas.Teacher.Models.TeacherLearning
;

    public sealed record ChannelCard(string Name, string? Description, bool IsPrivate);
