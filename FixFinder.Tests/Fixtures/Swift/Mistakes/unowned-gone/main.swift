class Owner { let name = "Ada" }
class Pet { unowned let owner: Owner; init(_ owner: Owner) { self.owner = owner } }
func make() -> Pet { return Pet(Owner()) }
let pet = make()
print(pet.owner.name)
