namespace Doka.Scim.Protocol.Mapping;

public sealed partial class ScimProfileMap<TTarget>
{
    /// <summary>Holds the compiled accessors of one target property and applies SCIM values to it.</summary>
    /// <remarks>
    ///     WHY: A class: its operations are stored as delegates in the field assignment, so the shared state lived on
    ///     the heap before it became a type of its own.
    /// </remarks>
    private sealed class FieldBinding<TValue>
    {
        private readonly Action<TTarget> _clear;
        private readonly Func<JsonElement, TValue> _converter;
        private readonly bool _keepOnRemoval;
        private readonly Func<TTarget, ScimLocalOverride<TValue>>? _localOverride;
        private readonly bool _nullable;
        private readonly Action<TTarget, TValue?> _setter;

        internal FieldBinding(
            Func<JsonElement, TValue> converter,
            Action<TTarget, TValue?> setter,
            Action<TTarget> clear,
            bool nullable,
            bool keepOnRemoval,
            Func<TTarget, ScimLocalOverride<TValue>>? localOverride
        )
        {
            _converter = converter;
            _setter = setter;
            _clear = clear;
            _nullable = nullable;
            _keepOnRemoval = keepOnRemoval;
            _localOverride = localOverride;
        }

        internal JsonElement Compute(
            JsonElement input
        )
        {
            if (input.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null))
            {
                var result = JsonSerializer.SerializeToElement(CheckValue(_converter(input)));
                if (result.ValueKind == JsonValueKind.Null
                    && !_nullable)
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.BadRequest,
                        ScimErrorKeywords.InvalidValue,
                        "The target field requires an assigned value.");
                }

                return result;
            }

            if (_keepOnRemoval)
            {
                return default;
            }

            if (!_nullable)
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.BadRequest,
                    ScimErrorKeywords.InvalidValue,
                    "The mapped application field cannot be cleared.");
            }

            return JsonSerializer.SerializeToElement<object?>(null);
        }

        internal bool ApplyOverride(
            TTarget target
        )
        {
            if (_localOverride?.Invoke(target) is not { IsSet: true } effective)
            {
                return false;
            }

            if (effective.Value is { } local)
            {
                _setter(target, local);
            }
            else if (_nullable)
            {
                _clear(target);
            }
            else
            {
                throw new InvalidOperationException("The local override cannot clear a required target field.");
            }

            return true;
        }

        internal void ApplySource(
            TTarget target,
            JsonElement input
        )
        {
            if (ApplyOverride(target))
            {
                return;
            }

            if (input.ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null))
            {
                _setter(target, CheckValue(_converter(input)));
            }
            else if (!_keepOnRemoval)
            {
                if (!_nullable)
                {
                    throw new ScimProtocolException(
                        ScimHttpStatusCodes.BadRequest,
                        ScimErrorKeywords.InvalidValue,
                        "The mapped application field cannot be cleared.");
                }

                _clear(target);
            }
        }

        internal void Set(
            TTarget target,
            JsonElement desired
        )
        {
            if (ApplyOverride(target))
            {
                return;
            }

            if (desired.ValueKind == JsonValueKind.Undefined)
            {
                return;
            }

            if (desired.ValueKind == JsonValueKind.Null)
            {
                if (!_nullable)
                {
                    throw new InvalidOperationException("The mapped target field is required.");
                }

                _clear(target);

                return;
            }

            _setter(target, CheckValue(desired.Deserialize<TValue>()));
        }

        internal void Validate(
            JsonElement input
        )
        {
            if (input.ValueKind == JsonValueKind.Null && _nullable)
            {
                return;
            }

            if (input.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.BadRequest,
                    ScimErrorKeywords.InvalidValue,
                    "The target field requires an assigned value.");
            }

            try
            {
                _ = CheckValue(input.Deserialize<TValue>());
            }
            catch (JsonException)
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.BadRequest,
                    ScimErrorKeywords.InvalidValue,
                    "The supplied field value has an incompatible type.");
            }
        }

        private TValue? CheckValue(
            TValue? mapped
        )
        {
            if (mapped is null
                && !_nullable)
            {
                throw new ScimProtocolException(
                    ScimHttpStatusCodes.BadRequest,
                    ScimErrorKeywords.InvalidValue,
                    "The target field requires an assigned value.");
            }

            return mapped;
        }
    }
}
