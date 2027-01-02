using UdonSharp;
using UnityEngine;
using VRC.SDKBase;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class NocturneBallContact : UdonSharpBehaviour
{
    public NocturneMatchState match;
    public int ballIndex;
    void OnCollisionEnter(Collision collision)
    {
        if(!Networking.IsOwner(match.gameObject)||!match.shotInProgress) return;
        ReboundFromCushion(collision);
        NocturneBallContact other=collision.gameObject.GetComponent<NocturneBallContact>();
        if(other!=null) match._RecordContact(ballIndex,other.ballIndex,false);
        // Only the cushion barriers count as a rail: putter heads, panels or
        // avatars must not cancel the no-rail foul.
        else if(match.vrRailColliders!=null&&collision.transform.IsChildOf(match.vrRailColliders.transform)) match._RecordContact(ballIndex,-1,true);
    }

    private void ReboundFromCushion(Collision collision)
    {
        // Only the six ball-only cushion barriers. Keep ball/ball, cloth and
        // pocket physics native, and leave slow cushion arrivals at rest.
        if(match.vrRailColliders==null||!collision.transform.IsChildOf(match.vrRailColliders.transform))return;
        Rigidbody ball=match.golf.balls[ballIndex];
        if(ball.isKinematic||!Networking.IsOwner(ball.gameObject))return;
        for(int i=0;i<collision.contactCount;i++)
        {
            Vector3 normal=collision.GetContact(i).normal;
            if(Mathf.Abs(normal.y)>.2f)continue;
            normal.y=0;normal.Normalize();
            // Unity/CCD can report the pair's relative velocity in either
            // collider order. The impact speed is its normal magnitude.
            float incoming=Mathf.Abs(Vector3.Dot(collision.relativeVelocity,normal));
            if(incoming<.15f)continue;
            float desired=incoming*.82f;
            float outgoing=Vector3.Dot(ball.velocity,normal);
            // Replace only the missing normal impulse, never bounce twice.
            if(outgoing<desired)ball.velocity+=normal*(desired-outgoing);
            return;
        }
    }
}
