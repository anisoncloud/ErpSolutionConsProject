using Microsoft.AspNetCore.Mvc.ModelBinding;

namespace Erp.Web.Models
{
    public static class LineFormModelState
    {
        /// <summary>
        /// Forms with line rows post every row, used or not. An empty number box cannot bind to a non-nullable
        /// number and fails with "The value '' is invalid", even on an unused row. This clears those errors so an
        /// empty box means 0: services skip unused rows and reject a used row whose required number is 0 with a
        /// clear message. Text that is not a number still fails, so it is never saved as 0 by mistake.
        /// </summary>
        public static void IgnoreEmptyLineBoxes(this ModelStateDictionary modelState, string prefix = "Lines[")
        {
            foreach (var (key, entry) in modelState)
                if (entry is not null && key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                    && string.IsNullOrWhiteSpace(entry.AttemptedValue) && entry.Errors.Count > 0)
                {
                    entry.Errors.Clear();
                    entry.ValidationState = ModelValidationState.Valid;
                }
        }
    }
}
