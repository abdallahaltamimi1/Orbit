param([switch]$AcademicYears, [switch]$ClassesSections, [switch]$StudentEnrollment, [switch]$Teaching, [switch]$TeacherLinks, [switch]$Timetables, [switch]$PublishedTimetables, [switch]$SchoolChannels, [switch]$TimetableDragRerun, [switch]$EducationalAssignments)

$ErrorActionPreference = 'Stop'
if (-not $env:ORBIT_PW) { $env:ORBIT_PW = 'playwright' }  # the Playwright package: set ORBIT_PW to its folder, or install it with npm
$OutputEncoding = [System.Text.UTF8Encoding]::new($false)
$testArguments = @(if ($EducationalAssignments) { '--educational-assignments' } elseif ($SchoolChannels) { '--school-channels' } elseif ($PublishedTimetables) { '--published-timetables' } elseif ($Timetables -or $TimetableDragRerun) { '--timetables' } elseif ($TeacherLinks) { '--teacher-links' } elseif ($Teaching) { '--teaching' } elseif ($StudentEnrollment) { '--student-enrollment' } elseif ($ClassesSections) { '--classes-sections' } elseif ($AcademicYears) { '--academic-years' })
$logName = if ($EducationalAssignments) { 'educational-assignments-phase11.log' } elseif ($SchoolChannels) { 'school-channels-phase10.log' } elseif ($PublishedTimetables) { 'published-timetables-phase9b.log' } elseif ($TimetableDragRerun) { 'timetables-phase9-drag-rerun.log' } elseif ($Timetables) { 'timetables-phase9.log' } elseif ($TeacherLinks) { 'teacher-links-phase8b.log' } elseif ($Teaching) { 'teaching-phase8.log' } elseif ($StudentEnrollment) { 'student-enrollment-phase7.log' } elseif ($ClassesSections) { 'classes-sections-phase6.log' } elseif ($AcademicYears) { 'academic-years-phase5.log' } else { 'school-review-phase4.log' }
$password = Read-Host 'Development Admin password for the HTTPS review tests' -AsSecureString
$pointer = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($password)
try {
    [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer) |
        node (Join-Path $PSScriptRoot 'school-review-phase4.cjs') @testArguments |
        Tee-Object (Join-Path $PSScriptRoot ('../.smoke-build/' + $logName))
    $mainExit = $LASTEXITCODE
    if (($SchoolChannels -or $EducationalAssignments) -and $TimetableDragRerun) {
        $timetableMode = if ($EducationalAssignments) { '--phase11-timetables' } else { '--timetables' }
        $timetableLog = if ($EducationalAssignments) { 'timetables-phase11-regression.log' } else { 'timetables-phase9-drag-rerun.log' }
        [Runtime.InteropServices.Marshal]::PtrToStringBSTR($pointer) |
            node (Join-Path $PSScriptRoot 'school-review-phase4.cjs') $timetableMode |
            Tee-Object (Join-Path $PSScriptRoot ('../.smoke-build/' + $timetableLog))
        Write-Host "Separate Phase 9 exit code: $LASTEXITCODE."
    }
    if ($mainExit -ne 0) { throw "HTTPS review tests failed with exit code $mainExit." }
}
finally {
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($pointer)
    $password.Dispose()
}
