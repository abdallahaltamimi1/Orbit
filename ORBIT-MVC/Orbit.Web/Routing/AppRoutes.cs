namespace Orbit.Web.Routing;

/// <summary>
/// The address of every main page, in one place. Controllers use these in their route attributes and C# code
/// uses them to build links, so an address is changed here and nowhere else. Razor views should prefer the
/// asp-controller / asp-action tag helpers, which read the same attributes.
///
/// The rule (ORBIT-MVC/docs/ROUTING.md): lowercase words joined by "-", never a file extension;
/// a page for one role starts with that role; account pages start with /account.
/// </summary>
public static class AppRoutes
{
    // Public pages
    public const string Home = "/";
    public const string Features = "/features";
    public const string About = "/about";
    public const string Contact = "/contact";
    public const string Pricing = "/pricing";
    public const string Lessons = "/lessons";
    public const string Lesson = "/lesson";
    public const string Lab = "/lab";
    public const string ForcesLab = "/lab/forces";
    public const string Simulations = "/lab/simulations";
    public const string CarLab = "/car-lab";
    public const string PresentationGuide = "/presentation-guide";
    public const string Jobs = "/jobs";

    // Account and identity
    public const string Login = "/account/login";
    public const string SchoolLogin = "/account/school-login";
    public const string Register = "/account/register";
    public const string SchoolRegister = "/account/school-register";
    public const string RegistrationComplete = "/account/register/complete";
    public const string Logout = "/account/logout";
    public const string AccessDenied = "/account/access-denied";
    public const string Profile = "/account/profile";
    public const string Settings = "/account/settings";

    // Pages shared by several signed-in roles
    public const string Notifications = "/notifications";
    public const string MeetingDetails = "/meetings/details";
    public const string LessonPlanner = "/lesson-planner";
    public const string Applications = "/applications";

    // Student
    public const string StudentDashboard = "/student/dashboard";
    public const string StudentTimetable = "/student/timetable";
    public const string Achievements = "/student/achievements";
    public const string StudentQuest = "/student/quest";
    public const string Practice = "/student/practice";
    public const string Quiz = "/student/quiz";
    public const string QuizResult = "/student/quiz-result";
    public const string SchoolTour = "/student/school-tour";

    // Teacher
    public const string TeacherDashboard = "/teacher/dashboard";
    public const string TeacherTimetable = "/teacher/timetable";
    public const string TeacherStudio = "/teacher/studio";

    // Teacher profiles, seen by teachers, schools and students
    public const string TeacherProfile = "/teachers/profile";
    public const string TeacherCvFile = "/teachers/profile/cv";
    public const string TeachingProfile = "/teachers/teaching-profile";

    // School
    public const string SchoolDashboard = "/school/dashboard";
    public const string SchoolManagement = "/school/management";
    public const string SchoolTeachers = "/school/teachers";

    // Administrator
    public const string AdminDashboard = "/admin/dashboard";
}
