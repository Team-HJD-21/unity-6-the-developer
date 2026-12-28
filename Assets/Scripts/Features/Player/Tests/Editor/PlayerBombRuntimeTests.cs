using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.Rendering;

public sealed class PlayerBombRuntimeTests
{
    private GameObject _bomb;
    private PlayerBombExplosion _explosion;
    [UnitySetUp]
    public IEnumerator SetUp()
    {
        yield return new EnterPlayMode();
        _bomb = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/bomb.prefab"),
            new Vector3(12000, 12000, 0), Quaternion.identity);
        _explosion = _bomb.GetComponent<PlayerBombExplosion>();
    }
    [UnityTearDown]
    public IEnumerator Cleanup()
    {
        if (_bomb != null) Object.DestroyImmediate(_bomb);
        if (Application.isPlaying) yield return new ExitPlayMode();
    }
    [UnityTest]
    public IEnumerator Detonation_HidesBodyAndTimer()
    {
        var bodyCollider = _bomb.GetComponent<Collider2D>();
        Assert.That(bodyCollider, Is.Not.Null);
        Assert.That(bodyCollider.enabled, Is.True);
        Assert.That(bodyCollider.isTrigger, Is.False);
        Assert.That(_bomb.GetComponent<Rigidbody2D>().bodyType, Is.EqualTo(RigidbodyType2D.Static));
        var timer=_bomb.GetComponentInChildren<TMPro.TextMeshPro>(true);
        Assert.That(timer.gameObject.activeSelf, Is.True);
        _explosion.Explode();
        Assert.That(bodyCollider.enabled, Is.False, "The explosion effect must not leave an invisible obstacle.");
        Assert.That(_bomb.GetComponent<PlayerDeviceBodyCollision>().enabled, Is.False);
        Assert.That(_bomb.GetComponent<SpriteRenderer>().enabled, Is.False);
        Assert.That(timer.gameObject.activeSelf, Is.False);
        yield break;
    }
    [UnityTest]
    public IEnumerator Detonation_ShowsShockwaveWithPixelExplosion()
    {
        Assert.That(_bomb.GetComponentsInChildren<LineRenderer>(true), Is.Empty);
        var bombData = new SerializedObject(_explosion);
        Assert.That(bombData.FindProperty("_radius").floatValue, Is.EqualTo(7.6f));
        _explosion.Explode();
        Assert.That(_bomb.transform.Find("Legacy Explosion").gameObject.activeSelf, Is.True);
        var animator = _bomb.transform.Find("Legacy Explosion").GetComponent<Animator>();
        Assert.That(animator.runtimeAnimatorController.name, Is.EqualTo("TimeBombExplosion"));
        Assert.That(animator.GetComponent<SpriteRenderer>().sprite.name, Is.EqualTo("BombBurst_0"));
        var shockwave = _bomb.GetComponentInChildren<LineRenderer>();
        Assert.That(shockwave, Is.Not.Null);
        Assert.That(shockwave.enabled, Is.True);
        Assert.That(shockwave.sharedMaterial, Is.Not.Null);
        Assert.That(shockwave.startColor.a, Is.GreaterThan(.5f));
        Assert.That(Vector3.Distance(_bomb.transform.position, shockwave.GetPosition(0)), Is.EqualTo(7.6f).Within(.002f));
        var visualData = new SerializedObject(_bomb.GetComponent<PlayerTimeBombVisual>());
        float referenceDiameter = visualData.FindProperty("_explosionDiameterAtScaleOne").floatValue;
        Assert.That(referenceDiameter * Mathf.Abs(animator.transform.lossyScale.x), Is.EqualTo(18f).Within(.001f));

        float deadline = Time.realtimeSinceStartup + 3f;
        while (shockwave.enabled && Time.realtimeSinceStartup < deadline) yield return null;

        Assert.That(shockwave.enabled, Is.False);
        Assert.That(shockwave.startColor.a, Is.Zero);
        animator.Play("Base Layer.effect", 0, .5f);
        animator.Update(0);
        Assert.That(animator.GetComponent<SpriteRenderer>().sprite.name, Is.EqualTo("BombBurst_4"));
    }
    [UnityTest]
    public IEnumerator Detonation_CannotRepeat()
    {
        Assert.That(_explosion.Explode(), Is.True);
        Assert.That(_explosion.Explode(), Is.False);
        yield break;
    }

    [UnityTest]
    public IEnumerator Detonation_KeepsLastDepthAfterGroundColliderIsDisabled()
    {
        var owner = new GameObject("Bomb depth owner", typeof(SpriteRenderer));
        try
        {
            owner.GetComponent<SpriteRenderer>().sortingOrder = 104;
            owner.transform.position = _bomb.transform.position + Vector3.up * 3;
            _explosion.BindOwner(owner.transform);
            var sorting = _bomb.GetComponent<SortingGroup>();
            Assert.That(sorting.sortingOrder, Is.EqualTo(105));
            Assert.That(_explosion.Explode(), Is.True);
            Assert.That(_bomb.GetComponent<PlayerDeviceSortingOrder>().enabled, Is.False);
            owner.transform.position += Vector3.down * 6;
            yield return null;
            Assert.That(sorting.sortingOrder, Is.EqualTo(105));
        }
        finally { Object.DestroyImmediate(owner); }
    }

    [TestCase(.5f, 6f)]
    [TestCase(2.5f, 9f)]
    [TestCase(5f, 10f)]
    public void Detonation_ScalesShockwaveAndSpriteRegardlessOfBodyScale(float bodyScale, float radius)
    {
        _bomb.transform.localScale = new Vector3(bodyScale, bodyScale * .8f, 1f);
        Vector3 originalBodyScale = _bomb.transform.localScale;
        var data = new SerializedObject(_explosion);
        data.FindProperty("_radius").floatValue = radius;
        data.ApplyModifiedPropertiesWithoutUndo();

        Assert.That(_explosion.Explode(), Is.True);
        var visualData = new SerializedObject(_bomb.GetComponent<PlayerTimeBombVisual>());
        float referenceDiameter = visualData.FindProperty("_explosionDiameterAtScaleOne").floatValue;
        float spriteScale = visualData.FindProperty("_explosionSpriteScale").floatValue;
        Transform effect = _bomb.transform.Find("Legacy Explosion");
        Assert.That(referenceDiameter * Mathf.Abs(effect.lossyScale.x), Is.EqualTo(radius * 2f * spriteScale).Within(.001f));
        Assert.That(referenceDiameter * Mathf.Abs(effect.lossyScale.y), Is.EqualTo(radius * 2f * spriteScale).Within(.001f));
        var shockwave = _bomb.GetComponentInChildren<LineRenderer>();
        Assert.That(shockwave.useWorldSpace, Is.True);
        for (int i = 0; i < shockwave.positionCount; i++)
            Assert.That(Vector3.Distance(_bomb.transform.position, shockwave.GetPosition(i)), Is.EqualTo(radius).Within(.002f));
        Assert.That(_bomb.transform.localScale, Is.EqualTo(originalBodyScale));
    }
}
