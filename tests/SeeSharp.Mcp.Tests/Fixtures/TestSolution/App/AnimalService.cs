using TestCore;
using TestCore.Attributes;

namespace TestApp;

[Tag("animals")]
public class AnimalService
{
    private readonly IAnimal[] _animals;

    public AnimalService()
    {
        _animals = new IAnimal[]
        {
            new Dog("Rex"),
            new Cat("Whiskers")
        };
    }

    [Tag("speak")]
    public string MakeAllSpeak()
    {
        return string.Join(", ", _animals.Select(a => a.Speak()));
    }

    public void MoveAll()
    {
        foreach (var animal in _animals)
            animal.Move();
    }

    public IAnimal? FindByName(string name)
    {
        return _animals.FirstOrDefault(a => a.Name == name);
    }
}
