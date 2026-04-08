namespace TestCore;

public interface IAnimal
{
    string Name { get; }
    string Speak();
    void Move();
}
