using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using Character;
using UnityEngine;

internal static class CharacterAppearance
{
    public static string Encode(CustomParameter parameters)
    {
        if (parameters == null)
            throw new InvalidOperationException("The character has no loaded appearance parameters.");

        var head = parameters.head;
        var body = parameters.body;
        var hair = parameters.hair;
        var wear = parameters.wear;
        var hairParts = new List<object>();
        if (hair != null && hair.parts != null)
        {
            foreach (var part in hair.parts)
            {
                hairParts.Add((object)part == null ? null : Fields(
                    "slot", hairParts.Count, "id", part.ID,
                    "hairColor", MaterialParameters(part.hairColor),
                    "accessoryColor", MaterialParameters(part.acceColor)));
            }
        }

        var garments = new List<object>();
        if (wear != null && wear.wears != null)
        {
            foreach (var item in wear.wears)
            {
                garments.Add((object)item == null ? null : Fields(
                    "slot", garments.Count, "type", item.type.ToString(), "id", item.id,
                    "color", MaterialParameters(item.color)));
            }
        }

        return Json(Fields(
            "schema", 1,
            "scope", "configuredAppearance",
            "body", body == null ? null : Fields(
                "skinId", body.bodyID, "skin", MaterialParameters(body.skinColor),
                "detailId", body.detailID, "detailWeight", body.detailWeight,
                "bodyHairId", body.underhairID, "bodyHairColor", MaterialParameters(body.underhairColor),
                "tattooId", body.tattooID, "tattooColor", body.tattooColor),
            "face", head == null ? null : Fields(
                "headId", head.headID, "skinId", head.faceTexID,
                "detailId", head.detailID, "detailWeight", head.detailWeight,
                "lipId", head.lipTexID, "lipColor", head.lipColor,
                "eyeshadowId", head.eyeshadowTexID, "eyeshadowColor", head.eyeshadowColor,
                "cheekId", head.cheekTexID, "cheekColor", head.cheekColor,
                "browId", head.eyeBrowID, "browColor", MaterialParameters(head.eyeBrowColor),
                "lashId", head.eyeLashID, "lashColor", MaterialParameters(head.eyeLashColor)),
            "hairParts", hairParts,
            "wear", wear == null ? null : Fields(
                "isSwimwear", wear.isSwimwear, "swimOptTop", wear.swimOptTop,
                "swimOptBottom", wear.swimOptBtm, "slots", garments)), 0) + "\n";
    }

    private static Dictionary<string, object> MaterialParameters(ColorParameter_Base parameter)
    {
        if (parameter == null)
            return null;
        var type = parameter.GetType();
        var values = Fields("type", type.Name);
        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
        {
            var value = field.GetValue(parameter);
            if (value is Color || value is Color32 || value is float || value is bool || value is int)
                values.Add(field.Name, value);
        }
        return values;
    }

    private static Dictionary<string, object> Fields(params object[] pairs)
    {
        var fields = new Dictionary<string, object>();
        for (int i = 0; i < pairs.Length; i += 2)
            fields.Add((string)pairs[i], pairs[i + 1]);
        return fields;
    }

    private static string Json(object value, int depth)
    {
        if (value == null)
            return "null";
        if (value is string)
            return MaterialExport.Quote((string)value);
        if (value is Color)
            return MaterialExport.ColorArray((Color)value);
        if (value is Color32)
            return MaterialExport.ColorArray((Color32)value);
        if (value is float)
            return MaterialExport.Number((float)value);
        if (value is int)
            return ((int)value).ToString(CultureInfo.InvariantCulture);
        if (value is bool)
            return (bool)value ? "true" : "false";

        var fields = value as Dictionary<string, object>;
        var items = new List<string>();
        string indent = new string(' ', (depth + 1) * 2);
        string close = "\n" + new string(' ', depth * 2);
        if (fields != null)
        {
            foreach (var field in fields)
                items.Add(MaterialExport.Quote(field.Key) + ": " + Json(field.Value, depth + 1));
            return items.Count == 0 ? "{}" : "{\n" + indent + string.Join(",\n" + indent, items.ToArray()) + close + "}";
        }
        var list = value as List<object>;
        if (list != null)
        {
            foreach (var item in list)
                items.Add(Json(item, depth + 1));
            return items.Count == 0 ? "[]" : "[\n" + indent + string.Join(",\n" + indent, items.ToArray()) + close + "]";
        }
        throw new InvalidOperationException("Unsupported appearance value: " + value.GetType().FullName);
    }
}
