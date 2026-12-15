namespace Orbit.Web.Models;

/// <summary>The shared, approved "quantity stepper" component's view model - one purchasable package line in an
/// extension-package purchase form. See wwwroot/shared/orbit-components.css (.o-stepper) and orbit-stepper.js
/// for the markup/behavior contract; Views/Shared/_OrbitStepper.cshtml renders it.</summary>
public sealed record OrbitStepperViewModel(string Label, string? Sub, string InputName, int Max, int UnitPriceCents, string Currency, string AriaDecrease, string AriaIncrease, string ErrorTemplate);
