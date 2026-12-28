#nullable enable annotations
#nullable disable warnings
using System;
using System.Numerics;

namespace DualFaceCover.Client.Clipping;

/// <summary>How far the skin reaches in every direction, taking the largest of all the player heads so that none of them shows through.</summary>
internal static class HeadShape
{
    private const int Size = 64;

    // Millimetres on a 64 x 64 grid, laid out like DirectionMap.
    private const string Data =
        "bGxra2pqa2trbGttcHN5g5Gp6fHxAQEBAQEBAQEBAQEBAQEBAQEBAQEBAfHx6qmQg3lzcG1ra2tra2pqa2trbGxra2pqampqa2tsbnF1fomc6fHxAQEBAQEBAQEBAQEB" +
        "AQEBAQEBAQEBAQEB8fHqnIl9dXFubGtrampqampra2tra2pqampqamtrbXBzeYOSrvLz8gEBAQEBAQEBAQEBAQEBAQEBAQEBAQEBAfLy8q6RgnhzcG1rampqampqampr" +
        "a2pqampqamtrbG1wdHuGmOL19gEBAQEBAQEBAQEBAebmAQEBAQEBAQEBAQEB9vXgmIZ7dHBta2pqampqampqa2trampqamprbGxtcXZ+i6X5+/cBAQEBAQEBAQEBAef8" +
        "++YBAQEBAQEBAQEBAfb6+Z+JfnVwbWtqampqampqampra2pqampqampsbnJ2f43H//8BAQEBAQEBAQEBAeX9///74wEBAQEBAQEBAQEB///Ei352cW1raWlpaWlpaWpq" +
        "a2pqaWlpaWlqbG5xd4CM//+0AQEBAQEBAQEB2eT////////n2tYBAQEBAQEBAbf//4p/dXBta2ppaGhpaWlqampqaWlpaWlpaWttcXd+iv//wAEBAQEB0tje4vX/////" +
        "/////vXk39jSAQEBAbPA//+IfXVwbGppaGhoaGlpaWpqamppaGhoaGlrbXB1fIb//8XBw8jQ2N7k8fr8////rav////8+vLn39rRysXAxv//hXpzbmxqaGhnZ2hoaGlp" +
        "amppaGdnZ2hoaWtvdHr//9vU2N3k6e3y9Pf4//+mop+foaT///b39PHs6uPe29bc//94cW1raWdnZmZnaGhoaWppaGhnZmZmZ2hqbXF2+/7q6urr7O3t7/T8/v+dnZ6i" +
        "oZ6cm/7++/Tu7ezr6urp6fz5dG9raWhmZmVmZmdoaGlqaWhnZmZlZWVmaGtvcnfw6urr7/Dy8vf6+5aXm5+ipaWinpuWlfr59vLy8fDs6unudXFtaWZlZGRkZWVmZ2hp" +
        "aWlnZmVkY2NjZGZobG90eHzt8fT39/Xzj5GVmZ6ipqmppqKdmZSQjfL19vfz8Ox6dnJua2dlY2NiY2NkZmZnaGhnZmVkY2JhYmNlZ2ptb3J1eHp+gYOFiY6Tl52ip6qs" +
        "rKqmoZyXko6IhIJ/e3h1c3Bta2hlY2FhYWFjY2RlZmdnZmVkY2FhYWJiY2VmaGpsbnJ1eX2AhIqPlJmfpaqsrayrqaWemJSPioV/e3d0b21saWZkY2FgX2BgYWJjZGVm" +
        "ZmVjYmFgX2BgYGFiY2VmaGxxdHh8gYSKj5WaoKaqrKysq6mloJmUj4qFgHt2cWxpZ2dlYmBfXl5eX2BhYWJjZmRjYmFgXl5eYmZqbGxtbWpsb3N3e4CEio6UmZ+lp6el" +
        "paempJ6Yk42JhH96dnFsaWlsbGxramZiXV1eX2BhYmNjYmFfXl1iaGtsbWxtbWxpa25ydnt+g4mNkpWZnZ2bmZqanJuYlJCMh4F9enVwbGhobGxsa2xramhjXF1eX2Fi" +
        "YmBfXlxja21tbGxsa2ppZ2lscHR5fIGHjI+Sk5SWmJiYl5WSkpGOioV/e3hzb2tnZmhpamtra2xramVcXF1fYGBeXVxoamxtbGppaWlnZGVnam1zdnp+hImLjY2Ojo6P" +
        "j46OjIuMioeCfXl1cm1qZmNlZmhoaGlra2tpZ1tcXV9fXVtoaWtsamlpaGhnYmBiZGhscHR4fYGDh4eIiouLi4qLioiIhoaCf3t2c3BsaGRhYGFmZ2dnaGlqamhnWlxd" +
        "XVtnaWpqaWdnZmVkYF1eYGNna25ydnp9gIKCgYOGjZCQjIaDgIGBf3x5dXFua2dkYV1dX2JjZWVnaGloZ2daW1tmaGlpaGZmZWRhXVtcXWBjZmltcXV3e31+fnyFipCS" +
        "ko+JhHx9fnx5dnNwbGlmY2BdWlpcYGJkZWVnaGhnZVpkZ2hoZ2VkX1xbWlpaXF5gY2ZqbnF0dnd6enl4g4qQkZGOiIJ4enp6dnVzcGxoZWJgXVpYWFlaW11iY2ZnZ2Zk" +
        "ZWdnZmZiXltbWllZWlxeYGNnam5xc3V1d3d0dICIjIyMi4Z8dHR2dnRzcnBtaWViX11aWFdWWFpaW2FhZmZlZGVmZmVfXltbW1hXWFpcXmFkZ2pucHJycnJxcHF0fYSE" +
        "hIJ5cnFucHFxcnFvbGlmYmBdW1hXVVdZWlpdXmNlZWNlZmRiXFpbW1lWV1haW15hZGdpbG9vb29vbmtrb3p/f399dW5qa25vbm5ubmtoZmNfXVtZV1VUV1laWlpgY2Nj" +
        "ZGRjXVxbW1lVVldYWVteYGRmaWpsbG5vb21qZ2p4e3t6eXBoZ2pub29tbGtpZ2ViX11bWVdVU1JWWVpbXWBiYmNjYF1cW1dUVVVWWFlbXmBjZWdoamtub21raGpvdHd3" +
        "dnVwa2ppam1ubWtqaGZkYl9dW1lXVVNSUlJZW1xfYWFhYV5cW1JTU1RVVldZW15gY2VoamxvcHBwb3BxcXFzdHNycnFvb3BxcXFva2lmZGJgXVtZV1VUU1JRUVdbXV9g" +
        "YF5cV1JSU1NUVVZXWVteYWRmamxub3BycnJyc3Nzc3NzdHR0c3NzcnJycG5raWVjYF1bWVdWVFNSUlFRWFtdX1xZUlJSU1NUVFVWWFpcX2JlaGttb3Fxc3NzdHV1dHNz" +
        "dHR1dXV0dHNzcnFvbGlnZGFeW1lYVlVUU1JSUVJSW1xTU1JSUlNTVFRVVlhaXF5iZWhrbW9xcnN0dHV1dXR0c3N0dXV1dXRzc3Jxb2xpZmRgXVtZWFZVVFNSUlJSUlJS" +
        "YFNTU1NTU1RUVVZYWVpdX2JlaWtub3Fzc3R0dHR0dHNzdHR0dHRzcnJwb21raGViXltaWFdWVVRTUlJSUlNTX2FUVFRUU1NUVVVWV1haXF5hY2dpbW5wcXJzc3Nzc3Ny" +
        "c3Nzc3NzcnFxb25saWZiX11bWVhXVlVUU1NTU1NTU19hVFRVVVVVVVVWV1dYWltdYGNmaWtsbm9xcnJzc3NycnJycnNycnFwb21raWZkYV5cWllYVlZVVVRUVFRUVFRf" +
        "YVVVVVZWVlZWV1dYWVpbXV9hZGhpa2xub3BxcnJycnFxcnJycXFwbm1samhlY2BeXFpZWFdWVlVVVlZVVVRUYGFWVVVWV1dXV1dYWVlaW11eYWRmaWpsbW5ucHFxcXFx" +
        "cXFwcXBvbm1sa2lnZGJgXlxaWVlYV1dXV1dXVlVVVWBhV1dWV1dYWFlZWVlaW1xdX2FjZWhqa2xub29wcG9vcHBvb29vb25tbGtpZmRiYF5dW1pZWVhZWVhYV1ZWVlZg" +
        "WFhYV1dYWVpaWlpaW1xdXV9hY2Vnamttbm9wcHBwb29vb29wcG9vbW1qaWZkYmBeXVxbWlpaWlpZWVhXV1dXWFpZWVlZWVpaW1tbXFxdXV5gYmNlZ2psbm9vcHBwcHBw" +
        "cHBwcHBwb25ta2lmZGJhX11dXFtbW1tbWlpZWFhYWFlbW1paWlpbW1xcXV1eXl5fYGJjZWdqbG5vcHFxcXFwcHBwcHFxcG9vbmtpZmVjYWBeXl1dXVxcW1taWllZWlpa" +
        "XVxcXFtbXF1dXV5fX19gYGFjZGZnamxucHFycnFxcXFxcXFxcXFwb21raWZlY2JhX19fX15eXVxcW1paW1tbW19eXl1dXF1dXl9fYGBhYWFiY2VmZ2psbnBxcnJycnJy" +
        "cnJycnJycG9ta2lmZWRjYWBgYGBfX15dXVxbXFxcXF1gYGBfXl5eXl9gYWFiYmJiY2RlZmdqbG1vcHJyc3JycnJycnJycXBubWtpZmVkY2JhYWFhYWBfXl1dXV1eXl5f" +
        "YmFhYWFgYGBgYWJiY2NjZGRlZWZoaWttbnBxcnJzc3Nzc3JycXBvbWxraWdmZWRjY2NjYmJhYF9fX19fX2BgYGNjY2NjYmJiYmNjZGRkZGVlZWZnaGlrbW5vcHFyc3Nz" +
        "c3NycnFwbm1sa2hoZmZlZGRjY2NjYmJhYWFhYWFhYWJlZGRlZWVlZGRkZWVlZWZmZmZnaGlqa2xub3BwcXJzdHNzcnFwb25ta2ppaGdnZmZlZWVlZGRkY2NjY2NjY2Nk" +
        "ZmZmZmZnZ2dnZ2dnZ2dnZ2doaGlpamtsbm9vcHFycnNzcnFxcG9ubWtqamlpaGdnZ2ZmZmZmZmVlZWVlZWVlZmdoaGloaGhpaWlpampqaWloaGlqamtsbG1ub3BxcnJy" +
        "cnJycXBvbmxra2tqaWloaGhoaWlpaWhnZ2dmZmdnZ2doaGlqamtra2tra2xsa2xrampqamtsbGxtbm9wcXFyc3JycXFwb25sbGtramppaWpqa2tra2tramppaWlpaGhn" +
        "aWlqa2tsbW1tbW5ubm1tbGxsa2trbGxsbW5vcHFxcnJycnFwcG5tbGxrbGtra2trbG1tbW1tbWxra2tqamloaGpqa2xsbW1ub29vcHBwb29ubW1sbG1tbW1tbm9wcXFy" +
        "cnFxcG9ubWxsbGxsbGxsbW1ub29vb25ubWxsbGtraWlqamttbW5vb3BwcXFycnFwb29ubm1tbW1tbW5vcHFxcXFxcHBvbm1tbW1tbW1tbm5vcHFxcXBwb25ubm1sa2pp" +
        "amprbG1ub3BxcXJzc3Nzc3Fwb29vbm5ubm5ub29wcXFxcXBvb25tbm1tbm5ub29wcXJzcnJycXBwb25tbGtqaWprbG1ubm9xcnJzc3R0dHRzcnJwcG9vbm9vbm5vb3Bx" +
        "cXBvb25ubm5ubm9vcHBxcnNzc3NzcnJwcG9ubWxrampra2xtbm9wcHJzdHR1dXV0dHNzcnFxcG9vb29vb29vcHBvb29ub25vb3BwcHFycnR1dXV0dHNycXBvbm5sa2tq" +
        "bGxtbW5ucHFyc3R0dXV2dXV0c3NycXFwcG9vb3Bvb3Bwb29vb29vb3BwcXJzc3R0dXV1dXRzcnFwb25tbWxramxsbW5ub3BxcnN0dHZ2dnZ2dnV0c3JxcXFwcHBwcHBw" +
        "cG9wcG9vcHBxcXJzc3R1dnZ2dnV0c3JxcG9ubm1sa2prbG1tbm9wcXN0dXV2dnZ2dnZ1dHRzcnJycXFwcHBwcHBwcHBwcHFxcXJzdHR1dXZ2dnZ1dHNycXBvbm1tbGtr" +
        "a2xtbW5vcHByc3R1dXZ2dnd2dnV0dHRzcnJycXBwcHBwcHBwcXFycnNzdHR1dnZ2dnZ2dXR0cnFwb29tbWxra2xsbW1ub29wcXJzdHV2d3d3d3Z2dXV0c3NycnJxcXBx" +
        "cXBwcXFycnNzdHR1dnZ3d3Z2dnV0c3JxcG9ubm1sbGtsbG1ub29vcHFyc3N0dXZ2d3d2dnZ1dHRzc3JycnFxcXFxcXJycnNzdHR1dnZ2d3d2dnV0c3NycXBvbm5tbGxs" +
        "bG1tbm9vcHFxcnNzdHV2d3d3d3Z2dXV1dHRzc3NycXFxcXJyc3NzdHV1dXZ2d3d3dnZ1dHNycnFwcG9vbm1tbA==";

    private static readonly DirectionMap Map = Load();

    public static float Radius(Vector3 direction) => Map.Sample(direction);

    private static DirectionMap Load()
    {
        var data = Convert.FromBase64String(Data);
        var map = new DirectionMap();
        for (var i = 0; i < DirectionMap.Count; i++)
        {
            var x = Math.Clamp(((i % DirectionMap.Size) + 0.5f) * Size / DirectionMap.Size - 0.5f, 0f, Size - 1.001f);
            var y = Math.Clamp(((i / DirectionMap.Size) + 0.5f) * Size / DirectionMap.Size - 0.5f, 0f, Size - 1.001f);
            var (column, row) = ((int)x, (int)y);
            var (fx, fy) = (x - column, y - row);
            float At(int c, int r) => data[(r * Size) + c];
            var top = (At(column, row) * (1 - fx)) + (At(column + 1, row) * fx);
            var bottom = (At(column, row + 1) * (1 - fx)) + (At(column + 1, row + 1) * fx);
            map.Values[i] = ((top * (1 - fy)) + (bottom * fy)) / 1000f;
        }

        return map;
    }
}
