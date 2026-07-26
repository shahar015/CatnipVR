using System.Collections.Generic;
using Newtonsoft.Json.Linq;

namespace Catnip.Core
{
    /// <summary>
    /// Checks a <see cref="SidecarManifest"/>'s internal consistency before the bridge ever tries
    /// to replay it. The sidecar is reattached inside IL2CPP on the headset, where a dangling
    /// <see cref="SidecarFieldKind.ComponentRef"/> or a duplicate component id would surface as an
    /// opaque runtime fault with no usable log (KTaNE's own logging is broken on Android). Catching
    /// it here -- at pack time on the PC, and again at install time -- turns that into a named error.
    /// <para>
    /// Semantic only: schema-version support and JSON well-formedness are enforced upstream by
    /// <see cref="CatmodPackage"/> before a document ever binds. This assumes a
    /// <see cref="SidecarManifest"/> that already deserialized.
    /// </para>
    /// </summary>
    public static class SidecarValidator
    {
        public static IReadOnlyList<string> Validate(SidecarManifest sidecar)
        {
            var errors = new List<string>();
            if (sidecar == null)
            {
                errors.Add("sidecar: missing or unparseable");
                return errors;
            }

            if (sidecar.SchemaVersion != CatmodPackage.SidecarSchemaVersion)
                errors.Add("sidecar: schemaVersion must be " + CatmodPackage.SidecarSchemaVersion);

            if (sidecar.Components == null)
                return errors;

            // Referential integrity needs the full id set first: a ComponentRef may legally point
            // forward to a component declared later in the list.
            var ids = new HashSet<string>();
            var duplicates = new HashSet<string>();
            for (var i = 0; i < sidecar.Components.Count; i++)
            {
                var id = sidecar.Components[i] == null ? null : sidecar.Components[i].Id;
                if (!string.IsNullOrEmpty(id) && !ids.Add(id))
                    duplicates.Add(id);
            }
            foreach (var dup in duplicates)
                errors.Add("sidecar: duplicate component id \"" + dup + "\"");

            for (var i = 0; i < sidecar.Components.Count; i++)
                ValidateComponent(sidecar.Components[i], i, ids, errors);

            return errors;
        }

        private static void ValidateComponent(SidecarComponent component, int index,
            HashSet<string> ids, List<string> errors)
        {
            var label = Label(component, index);
            if (component == null)
            {
                errors.Add("sidecar: " + label + ": component must not be null");
                return;
            }

            if (string.IsNullOrEmpty(component.Id))
                errors.Add("sidecar: " + label + ": id must be non-empty");
            if (string.IsNullOrWhiteSpace(component.TypeName))
                errors.Add("sidecar: " + label + ": typeName must be non-empty");
            // Empty is legal -- the prefab root has an empty path -- but null is a serialization bug.
            if (component.GameObjectPath == null)
                errors.Add("sidecar: " + label + ": gameObjectPath must not be null");

            if (component.Fields == null)
                return;
            foreach (var field in component.Fields)
                ValidateField(field, label, ids, errors);
        }

        private static void ValidateField(SidecarField field, string componentLabel,
            HashSet<string> ids, List<string> errors)
        {
            if (field == null)
            {
                errors.Add("sidecar: " + componentLabel + ": a field must not be null");
                return;
            }

            if (string.IsNullOrEmpty(field.Name))
            {
                errors.Add("sidecar: " + componentLabel + ": a field has an empty name");
                return; // nothing left to name this field by
            }

            var where = "sidecar: " + componentLabel + " field \"" + field.Name + "\"";

            if (field.Kind == SidecarFieldKind.Array)
            {
                if (field.ElementKind == null)
                {
                    errors.Add(where + " is an array but declares no elementKind");
                }
                else if (field.ElementKind == SidecarFieldKind.Array)
                {
                    // elementKind is a single kind; there is no representation for jagged arrays.
                    errors.Add(where + " elementKind must not be \"array\"");
                }
                else if (field.ElementKind == SidecarFieldKind.ComponentRef)
                {
                    ValidateComponentRefArray(field.Value, where, ids, errors);
                }
            }
            else
            {
                if (field.ElementKind != null)
                    errors.Add(where + " declares elementKind on a non-array field");
                if (field.Kind == SidecarFieldKind.ComponentRef)
                    ValidateComponentRef(field.Value, where, ids, errors);
            }
        }

        private static void ValidateComponentRefArray(JToken value, string where,
            HashSet<string> ids, List<string> errors)
        {
            var array = value as JArray;
            if (array == null)
            {
                errors.Add(where + " is a componentRef array but its value is not an array");
                return;
            }
            for (var j = 0; j < array.Count; j++)
                ValidateComponentRef(array[j], where + "[" + j + "]", ids, errors);
        }

        private static void ValidateComponentRef(JToken value, string where,
            HashSet<string> ids, List<string> errors)
        {
            var id = ComponentRefId(value);
            if (id == null)
                errors.Add(where + " has a malformed componentRef value");
            else if (!ids.Contains(id))
                errors.Add(where + " references unknown component id \"" + id + "\"");
        }

        /// <summary>
        /// Reads the componentId out of a ComponentRef value's canonical {"componentId": "..."}
        /// shape. Returns null when the value is not that shape -- a bare string, a number, a
        /// missing or non-string componentId -- so the caller reports it as malformed. Read by
        /// direct token inspection rather than ToObject so a wrong shape cannot throw here.
        /// </summary>
        private static string ComponentRefId(JToken value)
        {
            var obj = value as JObject;
            if (obj == null)
                return null;
            var token = obj["componentId"];
            if (token == null || token.Type != JTokenType.String)
                return null;
            var id = token.Value<string>();
            return string.IsNullOrEmpty(id) ? null : id;
        }

        private static string Label(SidecarComponent component, int index)
        {
            // Named by id when it has one; otherwise the position locates a component with no id.
            if (component != null && !string.IsNullOrEmpty(component.Id))
                return "component \"" + component.Id + "\"";
            return "component [" + index + "]";
        }
    }
}
